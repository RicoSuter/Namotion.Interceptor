using Microsoft.Extensions.Logging;
using Namotion.ZWave.SerialApi;

namespace Namotion.ZWave.Network;

/// <summary>
/// Adds and removes the nodes of one connection: which operations the controller supports, whether one can be started, and
/// the one that runs. Its members can be used from any thread unless they say otherwise.
/// </summary>
internal sealed class NetworkManagement
{
    private readonly SerialApiCapabilities _capabilities;
    private readonly Lazy<Task> _disposal;
    private readonly CancellationTokenSource _disposing = new();

    // Whether every STOP of the disposal was confirmed.
    private readonly TaskCompletionSource<bool> _disposalStop = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // Guards the state with the operation, so that only one operation can run. Only the gate is called under it, which
    // calls nothing.
    private readonly Lock _lock = new();
    private ZWaveNetworkManagementState _state;
    private volatile ZWaveNetworkOperation? _current;
    private bool _isDisposing;

    // The running operation or the last one, which can still need a STOP at the disposal after it ended.
    private ZWaveNetworkOperation? _last;

    public NetworkManagement(ZWaveNetwork network)
    {
        Network = network;
        InterviewGate = new InterviewGate(network);
        Disposing = _disposing.Token;
        _capabilities = network.Info.SerialApiCapabilities;
        _disposal = new Lazy<Task>(DisposeCoreAsync);
        if (network.Options.StopNetworkManagementOnConnect && (SupportsAddNode || SupportsRemoveNode || SupportsRemoveFailedNode))
        {
            _state = network.Info.IsStopConfirmed ? ZWaveNetworkManagementState.Ready : ZWaveNetworkManagementState.Blocked;
        }
    }

    public ZWaveNetwork Network { get; }

    /// <summary>Holds back the interviews while an operation runs or an added node is set up.</summary>
    public InterviewGate InterviewGate { get; }

    /// <summary>Canceled when the disposal starts, which ends the running operation without its own cleanup.</summary>
    public CancellationToken Disposing { get; }

    public ZWaveNetworkManagementState State
    {
        get
        {
            lock (_lock)
            {
                return _state;
            }
        }
    }

    public bool SupportsAddNode => _capabilities.Supports(FunctionId.AddNodeToNetwork);

    public bool SupportsRemoveNode => _capabilities.Supports(FunctionId.RemoveNodeFromNetwork);

    public bool SupportsRemoveFailedNode => _capabilities.Supports(FunctionId.RemoveFailedNode) && _capabilities.Supports(FunctionId.IsFailedNode);

    /// <inheritdoc cref="ZWaveController.StartAddNodeAsync"/>
    public Task<ZWaveNetworkOperation> StartAddNodeAsync(TimeSpan window, Func<byte, Task>? onNodeIdAssigned, CancellationToken cancellationToken) =>
        StartAsync(new AddNodeOperation(this, window, onNodeIdAssigned), SupportsAddNode, cancellationToken);

    /// <inheritdoc cref="ZWaveController.StartRemoveNodeAsync"/>
    public Task<ZWaveNetworkOperation> StartRemoveNodeAsync(TimeSpan window, CancellationToken cancellationToken) =>
        StartAsync(new RemoveNodeOperation(this, window), SupportsRemoveNode, cancellationToken);

    /// <inheritdoc cref="ZWaveController.StartRemoveFailedNodeAsync"/>
    public Task<ZWaveNetworkOperation> StartRemoveFailedNodeAsync(byte nodeId, CancellationToken cancellationToken) =>
        StartAsync(new RemoveFailedNodeOperation(this, nodeId), SupportsRemoveFailedNode, cancellationToken);

    /// <summary>
    /// On the dispatch loop: passes a callback of adding or removing to the running operation, which checks whether it
    /// belongs to it. Without one, it belongs to an earlier operation.
    /// </summary>
    public void HandleCallback(DataFrame frame)
    {
        if (_current is { } operation)
        {
            operation.PostCallback(frame);
        }
        else
        {
            Network.Logger.TryLog(LogLevel.Debug, null, "Ignored a callback of function 0x{Function:X2}: no operation runs.", frame.Function);
        }
    }

    /// <summary>Reads the node IDs the controller has in its memory.</summary>
    public async Task<IReadOnlySet<byte>> ReadNodeIdsAsync(CancellationToken cancellationToken)
    {
        var response = await Network.Driver.SendRequestAsync(FunctionId.GetSerialApiInitData, default, cancellationToken).ConfigureAwait(false);
        return StartupResponses.ParseNodeIds(response.Payload).ToHashSet();
    }

    /// <summary>Leaves <see cref="ZWaveNetworkManagementState.Running"/>; called once by the operation when it ends.</summary>
    public void End(ZWaveNetworkOperation operation)
    {
        lock (_lock)
        {
            _current = null;
            _state = operation.SettleStart() is null ? ZWaveNetworkManagementState.Ready : ZWaveNetworkManagementState.Blocked;
            InterviewGate.EndOperation();
        }

        Notify(Network.Controller.OnNetworkManagementStateChanged);
    }

    /// <summary>
    /// Ends the running operation and refuses new ones, before the driver is disposed. When the start of the last operation
    /// may have been written and its final STOP is not confirmed, or when the STOPs of the connect are not, sends them and
    /// waits for their ACKs, for at most <see cref="NetworkOperationLimits.StopOnDisposal"/> in total with the command that is
    /// being sent before them. Returns once the running operation completed; every call returns the same disposal. Never
    /// faults.
    /// </summary>
    public Task DisposeAsync() => _disposal.Value;

    /// <summary>
    /// For an operation that was aborted: returns whether its controller needs no STOP, or the STOP of the disposal was
    /// confirmed. Without a disposal, the connection ended, so no STOP can be sent.
    /// </summary>
    public async Task<bool> IsStoppedAfterAbortAsync(ZWaveNetworkOperation operation) =>
        operation.SettleStart() is null || (Disposing.IsCancellationRequested && await _disposalStop.Task.ConfigureAwait(false));

    /// <summary>Raises an event on the dispatch loop, unless the connection ended; returns without waiting.</summary>
    public void Notify(Action raise) => _ = NotifyAsync(raise);

    private Task<ZWaveNetworkOperation> StartAsync(ZWaveNetworkOperation operation, bool isSupported, CancellationToken cancellationToken)
    {
        // Checked and set in one step, before the first await.
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_isDisposing, typeof(ZWaveController));
            if (_state != ZWaveNetworkManagementState.Ready)
            {
                throw new InvalidOperationException($"No operation can be started, as the network management is {_state}.");
            }

            if (!isSupported)
            {
                throw new InvalidOperationException($"The Z-Wave controller does not support {operation.Kind}.");
            }

            _state = ZWaveNetworkManagementState.Running;
            _current = operation;
            _last = operation;

            // Under the lock, so that the hold of this operation follows the release by the last one.
            InterviewGate.BeginOperation();
        }

        Notify(Network.Controller.OnNetworkManagementStateChanged);
        return operation.StartAsync(cancellationToken);
    }

    private async Task DisposeCoreAsync()
    {
        ZWaveNetworkOperation? last;
        bool isBlockedByConnect;
        lock (_lock)
        {
            _isDisposing = true;
            last = _last;
            isBlockedByConnect = last is null && _state == ZWaveNetworkManagementState.Blocked;
        }

        await _disposing.CancelAsync().ConfigureAwait(false);
        var functions = isBlockedByConnect ? NetworkManagementFrames.GetStoppableFunctions(_capabilities) : [];
        if (last?.SettleStart() is { } function)
        {
            functions = [function];
        }

        _disposalStop.SetResult(await TryStopAsync(functions).ConfigureAwait(false));
        if (last is not null)
        {
            await last.Completion.ConfigureAwait(false);
        }

        _disposing.Dispose();
    }

    // Never faults.
    private async Task<bool> TryStopAsync(IEnumerable<byte> functions)
    {
        using var limit = new CancellationTokenSource(NetworkOperationLimits.StopOnDisposal, Network.Options.TimeProvider);
        var isConfirmed = true;
        foreach (var function in functions)
        {
            try
            {
                await Network.Driver.SendWithoutResponseAsync(function, NetworkManagementFrames.Stop(0), claim: null, limit.Token).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                Network.Logger.TryLog(LogLevel.Warning, exception, "The controller did not confirm the STOP of function 0x{Function:X2} before the disposal, so the next connection sends it.", function);
                isConfirmed = false;
            }
        }

        return isConfirmed;
    }

    // Never faults.
    private async Task NotifyAsync(Action raise)
    {
        try
        {
            await Network.InvokeAsync(raise).ConfigureAwait(false);
        }
        catch (Exception exception) when (Network.IsStoppedException(exception))
        {
            // The connection ended, so no event is raised any more.
        }
    }
}
