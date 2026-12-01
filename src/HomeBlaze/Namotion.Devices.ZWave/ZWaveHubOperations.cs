using Microsoft.Extensions.Logging;
using Namotion.ZWave;

namespace Namotion.Devices.ZWave;

/// <summary>
/// Starts and stops the operations of a hub that add and remove devices, handles their results and shows their state. An
/// operation is reserved under the hub's attempt lock before the SDK starts it outside the lock: a configuration change
/// comes either before the reservation, and then the start is refused when it needs a reconnect, or after it, and then the
/// reconnect waits until the result has been handled.
/// </summary>
/// <param name="hub">The hub.</param>
/// <param name="attemptLock">The hub's attempt lock. Not a property of the hub, as a subject's properties are boxed.</param>
internal sealed class ZWaveHubOperations(ZWaveHub hub, Lock attemptLock) : IDisposable
{
    /// <summary>How long stopping waits for the end of an operation.</summary>
    public static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(10);

    // Guarded by the hub's attempt lock. A reconnect is remembered for the end of the operation, and is pending from there
    // until the next connection works. The removed node is the one whose device the hub removes before it.
    private ZWaveHubOperation? _current;
    private bool _isReconnectRemembered;
    private bool _isReconnectPending;
    private (uint HomeId, byte NodeId)? _removed;
    private string? _lastResult;
    private DateTimeOffset? _lastResultTime;

    // Guarded by the hub's attempt lock: set while the stick may still remove a failed device, also in later connections.
    private ITimer? _removalTimer;
    private bool _isDisposed;

    // The requested writes of the state that are not done yet. Without a lock, as a write runs observers.
    private int _pendingStateWrites;

    /// <summary>Opens the pairing window, or restarts the one that is open or being opened.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="duration"/> is zero or negative.</exception>
    /// <exception cref="InvalidOperationException">It can't be started, or a device was already found.</exception>
    public async Task StartPairingAsync(TimeSpan? duration, CancellationToken cancellationToken)
    {
        if (duration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(duration), duration, "The duration must be positive.");
        }

        var window = duration ?? ZWaveNetworkOperation.DefaultWindow;
        window = window < ZWaveNetworkOperation.MaximumWindow ? window : ZWaveNetworkOperation.MaximumWindow;

        ZWaveHubOperation operation;
        bool isRestart;
        lock (attemptLock)
        {
            isRestart = _current is { Kind: ZWaveHubOperationKind.AddingDevice };
            operation = isRestart ? _current! : Reserve(ZWaveHubOperationKind.AddingDevice, hub.Controller);
        }

        if (!isRestart)
        {
            await StartAsync(operation, token => operation.Controller.StartAddNodeAsync(window, nodeId => OnNodeIdAssignedAsync(operation, nodeId), token), cancellationToken);
            return;
        }

        var network = await operation.Started.Task.WaitAsync(cancellationToken);
        try
        {
            network.RestartWindow(window);
        }
        catch (InvalidOperationException exception)
        {
            throw new InvalidOperationException("The time can no longer be restarted, as a device was found or pairing ends.", exception);
        }
    }

    /// <summary>Makes the stick wait for a device to remove.</summary>
    /// <exception cref="InvalidOperationException">It can't be started.</exception>
    public Task StartRemovingAsync(CancellationToken cancellationToken)
    {
        var operation = Reserve(ZWaveHubOperationKind.RemovingDevice, hub.Controller);
        return StartAsync(operation, token => operation.Controller.StartRemoveNodeAsync(ZWaveNetworkOperation.DefaultWindow, token), cancellationToken);
    }

    /// <summary>
    /// Removes a failed node of the controller, and returns once the stick accepted it. The rest doesn't need the device.
    /// </summary>
    /// <exception cref="InvalidOperationException">It can't be started, also when the hub has another controller now, or a check failed.</exception>
    public Task StartRemovingFailedAsync(ZWaveController controller, byte nodeId, CancellationToken cancellationToken) =>
        StartAsync(Reserve(ZWaveHubOperationKind.RemovingFailedDevice, controller), token => controller.StartRemoveFailedNodeAsync(nodeId, token), cancellationToken);

    /// <summary>
    /// Stops the operation of the kind, if one runs: cancels its start, or waits for its end, for at most
    /// <see cref="StopTimeout"/>. Once a device was found, it returns at once and the operation goes on.
    /// </summary>
    public async Task StopAsync(ZWaveHubOperationKind kind, CancellationToken cancellationToken)
    {
        ZWaveHubOperation operation;
        lock (attemptLock)
        {
            if (_current is null || _current.Kind != kind)
            {
                return;
            }

            operation = _current;
            operation.IsStopRequested = true;
            _ = operation.StartCancellation?.CancelAsync();
            operation.Network?.RequestStop();
        }

        try
        {
            await Task.WhenAny(operation.Handled.Task, operation.DeviceFound.Task).WaitAsync(StopTimeout, hub.TimeProvider, cancellationToken);
        }
        catch (TimeoutException)
        {
            // The cleanup continues, and the state shows its step.
        }
    }

    /// <summary>Under the hub's attempt lock: throws while an operation runs.</summary>
    /// <exception cref="InvalidOperationException">An operation runs.</exception>
    public void ThrowIfRunning()
    {
        if (_current is not null)
        {
            throw new InvalidOperationException("The hub can't reconnect while a device is added or removed.");
        }
    }

    /// <summary>Under the hub's attempt lock: remembers a reconnect for the end of the running operation; false without one.</summary>
    public bool TryRememberReconnect()
    {
        _isReconnectRemembered = _current is not null;
        return _isReconnectRemembered;
    }

    /// <summary>
    /// After a disconnect, before the next connect: waits until the result of an operation on the old connection was
    /// handled. The SDK already ended it, so this doesn't wait for the stick. Returns the node that it removed from the
    /// network, once.
    /// </summary>
    public async Task<(uint HomeId, byte NodeId)?> CompleteDisconnectAsync()
    {
        Task handled;
        lock (attemptLock)
        {
            handled = _current?.Handled.Task ?? Task.CompletedTask;
        }

        await handled;
        lock (attemptLock)
        {
            var removed = _removed;
            _removed = null;
            return removed;
        }
    }

    /// <summary>The hub published its new connection, which also completes a reconnect.</summary>
    public void OnConnected()
    {
        lock (attemptLock)
        {
            _isReconnectPending = false;
        }

        RefreshState();
    }

    /// <summary>Before the next connect: adds to the last result that the deletion after it is not saved.</summary>
    public void OnDeletionNotSaved()
    {
        lock (attemptLock)
        {
            _lastResult += ZWaveHubOperationText.DeletionNotSaved;
        }

        RefreshState();
    }

    /// <summary>
    /// Writes the current state to the hub's properties. When another thread, or an observer on this one, does it already,
    /// that one does it again instead, so nothing waits here and the last write has the last state.
    /// </summary>
    public void RefreshState()
    {
        if (Interlocked.Increment(ref _pendingStateWrites) > 1)
        {
            return;
        }

        int written;
        do
        {
            written = Volatile.Read(ref _pendingStateWrites);
            WriteState();
        }
        while (Interlocked.Add(ref _pendingStateWrites, -written) != 0);
    }

    /// <summary>Stops the timer. An operation that ends afterwards starts none.</summary>
    public void Dispose()
    {
        lock (attemptLock)
        {
            _isDisposed = true;
            _removalTimer?.Dispose();
        }
    }

    // In one step under the attempt lock: the checks, the capture of the controller with its home ID, and the reservation.
    private ZWaveHubOperation Reserve(ZWaveHubOperationKind kind, ZWaveController? controller)
    {
        lock (attemptLock)
        {
            var isConnected = controller is not null && controller == hub.Controller && !hub.IsAttemptEnding;
            var isBusy = _current is not null || _isReconnectPending;
            if (ZWaveHubOperationText.GetBlockedReason(isConnected, controller?.HomeId == hub.HomeId, controller?.NetworkManagementState, isBusy, _removalTimer is not null) is { } reason)
            {
                throw new InvalidOperationException(reason);
            }

            _current = new ZWaveHubOperation(kind, controller!);
            return _current;
        }
    }

    // Outside every lock. Ends the reservation when the start failed without changing anything, also while the caller's
    // context is blocked, as the background service waits for the end of the operation.
    private async Task StartAsync(ZWaveHubOperation operation, Func<CancellationToken, Task<ZWaveNetworkOperation>> start, CancellationToken cancellationToken)
    {
        RefreshState();
        using var startCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        lock (attemptLock)
        {
            operation.StartCancellation = startCancellation;
            if (operation.IsStopRequested)
            {
                _ = startCancellation.CancelAsync();
            }
        }

        try
        {
            var network = await start(startCancellation.Token).ConfigureAwait(false);
            operation.Started.SetResult(network);
            Attach(operation, network);
        }
        catch (Exception exception)
        {
            operation.Started.SetException(operation.IsStopRequested ? new InvalidOperationException("It was stopped before the stick was ready.", exception) : exception);
            if (exception is ZWaveNetworkOperationException { Operation: var network })
            {
                Attach(operation, network);
            }
            else
            {
                End(operation, result: null);
            }
        }
        finally
        {
            lock (attemptLock)
            {
                operation.StartCancellation = null;
            }
        }

        await operation.Started.Task;
    }

    // The operation of the SDK exists once its start succeeded, or failed after it may have reached the stick.
    private void Attach(ZWaveHubOperation operation, ZWaveNetworkOperation network)
    {
        network.Changed += (_, _) => OnChanged(operation, network);
        lock (attemptLock)
        {
            operation.Network = network;
            if (operation.IsStopRequested)
            {
                network.RequestStop();
            }
        }

        OnChanged(operation, network);
        _ = HandleResultAsync(operation, network);
    }

    private void OnChanged(ZWaveHubOperation operation, ZWaveNetworkOperation network)
    {
        if (network.IsDeviceFound)
        {
            operation.DeviceFound.TrySetResult();
        }

        RefreshState();
    }

    /// <summary>
    /// Deletes the saved data of the assigned ID, outside the SDK's dispatch loop and while the stick goes on. Doesn't wait
    /// for the save, so that a slow disk can't delay the setup of a battery device. Throws when it can't be deleted, so that
    /// the node isn't published with it.
    /// </summary>
    internal Task OnNodeIdAssignedAsync(ZWaveHubOperation operation, byte nodeId)
    {
        lock (attemptLock)
        {
            // Not for an operation that ended meanwhile, as the node ID may mean another device in a newer connection.
            if (_current != operation || !hub.TryDeleteDeviceConfiguration(operation.Controller.HomeId, nodeId))
            {
                throw new InvalidOperationException($"The saved data of number {nodeId} can't be deleted, as the configured network changed or the operation ended.");
            }

            operation.DeletionSave = hub.SaveDeletionAsync(nodeId);
        }

        return Task.CompletedTask;
    }

    private async Task HandleResultAsync(ZWaveHubOperation operation, ZWaveNetworkOperation network) =>
        End(operation, await network.Completion.ConfigureAwait(false));

    // Ends the operation in one step with the reconnect it needs, so that no other one starts before that reconnect. The
    // result is null when nothing changed.
    private void End(ZWaveHubOperation operation, ZWaveNetworkOperationResult? result)
    {
        lock (attemptLock)
        {
            if (result is not null)
            {
                _removed = result is { Outcome: ZWaveNetworkOperationOutcome.Removed, NodeId: { } nodeId } ? (operation.Controller.HomeId, nodeId) : null;
                _lastResult = ZWaveHubOperationText.GetResult(operation, result);
                _lastResultTime = hub.TimeProvider.GetUtcNow();
                if (operation.Kind == ZWaveHubOperationKind.RemovingFailedDevice && result.Outcome == ZWaveNetworkOperationOutcome.Unclear && !_isDisposed)
                {
                    _removalTimer = hub.TimeProvider.CreateTimer(_ => EndRemovalWait(), null, ZWaveNetworkOperation.FailedNodeRemovalTimeout, Timeout.InfiniteTimeSpan);
                }
            }

            if (_isReconnectRemembered || (result is not null && NeedsReconnect(operation.Kind, result.Outcome)))
            {
                _isReconnectPending = true;
                hub.CancelAttempt();
            }

            _isReconnectRemembered = false;
            _current = null;
        }

        // First, as the background service waits for it before it connects again.
        operation.Handled.SetResult();
        RefreshState();
        if (result is not null)
        {
            hub.TryRun(() => hub.Logger.LogInformation("The operation {Kind} ended: {Outcome}, node {NodeId}.", operation.Kind, result.Outcome, result.NodeId));
        }
    }

    private void EndRemovalWait()
    {
        lock (attemptLock)
        {
            _removalTimer?.Dispose();
            _removalTimer = null;
        }

        RefreshState();
    }

    // Devices leave only in a reconnect. A failed removal has a result only once it may have started.
    private static bool NeedsReconnect(ZWaveHubOperationKind kind, ZWaveNetworkOperationOutcome outcome) =>
        kind != ZWaveHubOperationKind.AddingDevice || outcome == ZWaveNetworkOperationOutcome.Unclear;

    // Reads everything under the lock first and writes it outside. One write runs at a time. Never throws.
    private void WriteState()
    {
        ZWaveController? controller;
        ZWaveHubOperation? operation;
        ZWaveNetworkOperation? network;
        bool isReconnectPending;
        bool mayStillRemove;
        string? lastResult;
        DateTimeOffset? lastResultTime;
        lock (attemptLock)
        {
            controller = hub.Controller;
            operation = _current;
            network = operation?.Network;
            isReconnectPending = _isReconnectPending;
            mayStillRemove = _removalTimer is not null;
            lastResult = _lastResult;
            lastResultTime = _lastResultTime;
        }

        // Each on its own, so that an observer that throws for one property doesn't prevent the others.
        var state = controller?.NetworkManagementState;
        hub.TryRun(() => hub.OperationController = controller);
        hub.TryRun(() => hub.IsPairing = GetIsPairing(state, operation, network));
        hub.TryRun(() => hub.OperationStep = operation is null ? null : network?.Step ?? ZWaveNetworkOperationStep.Starting);
        hub.TryRun(() => hub.OperationDeadline = network?.Deadline);
        hub.TryRun(() => hub.LastOperationTime = lastResultTime);
        hub.TryRun(() => hub.LastOperationResult = lastResult);

        // Last, so that a reader that sees that an operation can be started or ended also sees the rest.
        hub.TryRun(() => hub.NetworkManagementState = state);
        hub.TryRun(() => hub.IsReconnectPending = isReconnectPending);
        hub.TryRun(() => hub.MayStillRemoveDevice = mayStillRemove);
        hub.TryRun(() => hub.CurrentOperation = operation?.Kind ?? ZWaveHubOperationKind.None);
    }

    // Null until this connection confirmed STOP. True from the ready stick until a device is found, or until the operation
    // ended when none was found.
    private static bool? GetIsPairing(ZWaveNetworkManagementState? state, ZWaveHubOperation? operation, ZWaveNetworkOperation? network) =>
        state is ZWaveNetworkManagementState.Ready or ZWaveNetworkManagementState.Running
            ? operation is { Kind: ZWaveHubOperationKind.AddingDevice, Started.Task.IsCompletedSuccessfully: true } && network is { IsDeviceFound: false }
            : null;
}
