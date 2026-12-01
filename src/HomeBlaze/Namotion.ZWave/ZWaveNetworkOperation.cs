using Microsoft.Extensions.Logging;
using Namotion.ZWave.Network;
using Namotion.ZWave.SerialApi;

namespace Namotion.ZWave;

/// <summary>
/// A running or completed operation that adds or removes a node. Once its start returned it, only
/// <see cref="RequestStop"/>, a time limit, a connection failure or <see cref="ZWaveController.DisposeAsync"/> ends it.
/// Every public member can be used from any thread.
/// </summary>
public abstract class ZWaveNetworkOperation
{
    private readonly TaskCompletionSource<ZWaveNetworkOperation> _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<ZWaveNetworkOperationResult> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // Guards every change of the status, so that a restart of the window and its end exclude each other. Nothing is called
    // under it that takes another lock.
    private readonly Lock _statusLock = new();
    private volatile NetworkOperationStatus _status;

    private protected ZWaveNetworkOperation(NetworkManagement management, ZWaveNetworkOperationKind kind, byte? nodeId = null)
    {
        _status = new NetworkOperationStatus(ZWaveNetworkOperationStep.Starting, nodeId);
        Management = management;
        Kind = kind;
        Inputs = new NetworkOperationInputs(Network.Options.TimeProvider);
    }

    /// <summary>The recommended window: 2 minutes.</summary>
    public static TimeSpan DefaultWindow => NetworkOperationLimits.DefaultWindow;

    /// <summary>The longest window: 5 minutes.</summary>
    public static TimeSpan MaximumWindow => NetworkOperationLimits.MaximumWindow;

    /// <summary>How long the controller may take to remove a failed node, see <see cref="ZWaveController.StartRemoveFailedNodeAsync"/>.</summary>
    public static TimeSpan FailedNodeRemovalTimeout => NetworkOperationLimits.FailedNodeRemoval;

    public ZWaveNetworkOperationKind Kind { get; }

    public ZWaveNetworkOperationStep Step => Status.Step;

    /// <summary>When the window ends; null while it is not open.</summary>
    public DateTimeOffset? Deadline => Status.Window?.EndsAt;

    /// <summary>
    /// The node ID the controller assigned, or the one it reported while removing, if it was in use in this network, or the
    /// failed node's. Null while none of them is known.
    /// </summary>
    public byte? NodeId => Status.NodeId;

    /// <summary>Whether the controller found a device. It then finishes with the device, also after <see cref="RequestStop"/>.</summary>
    public bool IsDeviceFound => Status.IsDeviceFound;

    /// <summary>
    /// <see cref="Step"/>, <see cref="Deadline"/>, <see cref="NodeId"/> or <see cref="IsDeviceFound"/> changed. Raised on the
    /// dispatch loop after the change, so it can already have changed again, and no longer raised once the connection ended;
    /// <see cref="Completion"/> then still completes. A handler that throws is logged and the next handlers still run. A
    /// handler must not block, as it delays every other state change and event.
    /// </summary>
    public event EventHandler<EventArgs>? Changed;

    /// <summary>
    /// Completes with the result once the operation ended, also after a connection failure or a disposal; never faults. When
    /// it completes, <see cref="ZWaveController.NetworkManagementState"/> has left
    /// <see cref="ZWaveNetworkManagementState.Running"/>.
    /// </summary>
    public Task<ZWaveNetworkOperationResult> Completion => _completion.Task;

    private protected NetworkOperationStatus Status => _status;

    private protected NetworkManagement Management { get; }

    private protected ZWaveNetwork Network => Management.Network;

    /// <summary>Decides whether the start request is written.</summary>
    private protected RequestClaim StartClaim { get; } = new();

    /// <summary>Canceled when the connection ended or is being disposed: the operation then ends without its own cleanup.</summary>
    private protected CancellationToken Aborted { get; private set; }

    /// <summary>What the loop of an operation with a window waits for.</summary>
    private protected NetworkOperationInputs Inputs { get; }

    /// <summary>Starts the open window again, so that it ends after <paramref name="window"/> from now.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="window"/> is not positive or longer than <see cref="MaximumWindow"/>.</exception>
    /// <exception cref="InvalidOperationException">The window is not open: a device was found, it ended, it is being stopped, or the operation has none.</exception>
    public void RestartWindow(TimeSpan window)
    {
        ThrowIfInvalidWindow(window);
        if (!TryUpdate(status => status.Step == ZWaveNetworkOperationStep.WaitingForDevice ? status with { Window = StartDeadline(window) } : null))
        {
            throw new InvalidOperationException("The operation does not wait for a device.");
        }

        Inputs.Post(new WakeInput());
    }

    /// <summary>
    /// Closes the open window and returns without waiting; does nothing without one. Once a device was found, the
    /// operation goes on, as interrupting the controller could leave the device partly added.
    /// </summary>
    public void RequestStop()
    {
        if (TryUpdate(static status => status.Step == ZWaveNetworkOperationStep.WaitingForDevice ? CloseWindow(status) : null))
        {
            Inputs.Post(new WakeInput());
        }
    }

    /// <summary>
    /// Runs the checks, sends the start and returns once it succeeded, see <see cref="ZWaveController.StartAddNodeAsync"/>
    /// for the exceptions. The token only cancels starting.
    /// </summary>
    internal async Task<ZWaveNetworkOperation> StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, Management.Disposing);
            await PrepareAsync(linked.Token).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            Complete(CreateResult(ZWaveNetworkOperationOutcome.Unclear, isStopConfirmed: true));
            if (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested)
            {
                throw Network.CreateStoppedException();
            }

            throw;
        }

        _ = RunAsync();

        // Runs at once when the token is already canceled.
        using var registration = cancellationToken.Register(CancelStart);
        return await _started.Task.ConfigureAwait(false);
    }

    /// <summary>
    /// For the end of the operation or the connection: cancels a start that is still queued, so that it is certain whether
    /// one may have been written. If so, returns its function until the controller confirmed the final STOP, otherwise null.
    /// </summary>
    internal virtual byte? SettleStart() => null;

    /// <summary>On the dispatch loop: takes a callback frame of adding or removing.</summary>
    internal void PostCallback(DataFrame frame) => Inputs.Post(new FrameInput(frame));

    private protected static void ThrowIfInvalidWindow(TimeSpan window)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(window, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(window, MaximumWindow);
    }

    private protected static NetworkOperationStatus CloseWindow(NetworkOperationStatus status) =>
        status with { Step = ZWaveNetworkOperationStep.Finishing, Window = null };

    /// <summary>
    /// Runs the checks before the start request; a failure ends the operation, as nothing changed yet. Reads the node list
    /// and throws when its IDs are not the <see cref="ZWaveNetwork.KnownNodeIds"/>. These are the IDs in use from then on, as
    /// only a successful add changes them, at its end.
    /// </summary>
    private protected virtual async Task PrepareAsync(CancellationToken cancellationToken)
    {
        if (!IsUnchanged(await Management.ReadNodeIdsAsync(cancellationToken).ConfigureAwait(false)))
        {
            throw new InvalidOperationException("The node list differs from the one this connection knows. Reconnect first.");
        }
    }

    /// <summary>
    /// Sends the start request, reports the end of the start with <see cref="CompleteStart"/>, <see cref="RefuseStart"/> or
    /// <see cref="FailStart"/>, and returns the result. Throws only when the connection ended or is being disposed.
    /// </summary>
    private protected abstract Task<ZWaveNetworkOperationResult> ExecuteAsync();

    /// <summary>
    /// The caller canceled the start. Called before a start request that is still queued is canceled, so the operation
    /// cancels it itself to find out whether it's written. Called from any thread, also once the start succeeded, when it
    /// has no effect.
    /// </summary>
    private protected abstract void OnStartCanceled();

    private protected void CompleteStart() => _started.TrySetResult(this);

    /// <summary>Fails the start without the operation, as nothing changed.</summary>
    private protected void RefuseStart(Exception failure) => _started.TrySetException(failure);

    /// <summary>
    /// Fails the start: with the operation when its request may have been written, and otherwise with
    /// <paramref name="failure"/>, as a request that is still queued is then never written.
    /// </summary>
    private protected void FailStart(string message, Exception failure) =>
        _started.TrySetException(StartClaim.TryCancel() ? failure : new ZWaveNetworkOperationException(this, message, failure));

    private protected OperationDeadline StartDeadline(TimeSpan limit)
    {
        var timeProvider = Network.Options.TimeProvider;
        return new OperationDeadline(timeProvider.GetTimestamp(), limit, timeProvider.GetUtcNow() + limit);
    }

    /// <summary>
    /// Changes the status and raises the event, unless <paramref name="update"/> returns null; exclusive with every other
    /// change. Returns whether it changed.
    /// </summary>
    private protected bool TryUpdate(Func<NetworkOperationStatus, NetworkOperationStatus?> update)
    {
        lock (_statusLock)
        {
            if (update(_status) is not { } status)
            {
                return false;
            }

            _status = status;
        }

        Management.Notify(() => EventInvoker.Raise(Changed, this, EventArgs.Empty, Network.Logger));
        return true;
    }

    /// <summary>Whether the node list is the one before the start.</summary>
    private protected bool IsUnchanged(IReadOnlySet<byte> nodeIds) => nodeIds.SetEquals(Network.KnownNodeIds);

    /// <summary>
    /// While removing, whether the only change of the node list is that the operation's node, which was in use and is not
    /// the controller, is gone.
    /// </summary>
    private protected bool IsOnlyNodeRemoved(IReadOnlySet<byte> nodeIds) =>
        NodeId is { } nodeId && nodeId != Network.OwnNodeId && nodeIds.SetEquals(Network.KnownNodeIds.Except([nodeId]));

    /// <summary>Reads the node IDs after the operation, or returns null when they can't be read.</summary>
    private protected async Task<IReadOnlySet<byte>?> TryReadNodeIdsAsync()
    {
        TryUpdate(static status => status with { Step = ZWaveNetworkOperationStep.CheckingNodes });
        try
        {
            return await Management.ReadNodeIdsAsync(Aborted).ConfigureAwait(false);
        }
        catch (ZWaveException exception) when (exception is not ZWaveConnectionException)
        {
            Network.Logger.TryLog(LogLevel.Warning, exception, "Reading the node list after {Kind} failed, so its result is unclear.", Kind);
            return null;
        }
    }

    private protected ZWaveNetworkOperationResult CreateResult(ZWaveNetworkOperationOutcome outcome, bool isStopConfirmed) =>
        new(outcome, NodeId, Status.IsController, isStopConfirmed);

    // In this order, so that an operation whose canceled request the driver already skipped knows who canceled it.
    private void CancelStart()
    {
        OnStartCanceled();
        StartClaim.TryCancel();
    }

    // Never faults.
    private async Task RunAsync()
    {
        using var abort = CancellationTokenSource.CreateLinkedTokenSource(Network.Stopping, Management.Disposing);
        Aborted = abort.Token;
        ZWaveNetworkOperationResult result;
        try
        {
            result = await ExecuteAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            if (!Aborted.IsCancellationRequested && !Network.IsStoppedException(exception))
            {
                Network.Logger.TryLog(LogLevel.Error, exception, "The operation {Kind} failed unexpectedly.", Kind);
            }

            FailStart("The connection to the Z-Wave controller ended while the operation started.", Network.CreateStoppedException());
            result = CreateResult(ZWaveNetworkOperationOutcome.Unclear, await Management.IsStoppedAfterAbortAsync(this).ConfigureAwait(false));
        }

        Complete(result);
    }

    // The state before the completion, so that a caller that waited for it can start the next operation.
    private void Complete(ZWaveNetworkOperationResult result)
    {
        Management.End(this);
        TryUpdate(static status => status with { Step = ZWaveNetworkOperationStep.Completed, Window = null });
        _completion.TrySetResult(result);
    }
}
