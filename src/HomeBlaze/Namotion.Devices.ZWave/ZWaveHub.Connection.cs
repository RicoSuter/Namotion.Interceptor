using HomeBlaze.Abstractions;
using Microsoft.Extensions.Logging;
using Namotion.ZWave;
using Namotion.ZWave.DeviceDatabase;
using Namotion.ZWave.NodeCache;

namespace Namotion.Devices.ZWave;

public partial class ZWaveHub
{
    internal static readonly TimeSpan InitialReconnectDelay = TimeSpan.FromSeconds(3);
    internal static readonly TimeSpan MaximumReconnectDelay = TimeSpan.FromMinutes(5);

    private const string HomeIdMismatchMessage = "The stick belongs to another network than the configured one, so device names and hidden devices are not applied.";

    // Cleared under _attemptLock, so that an operation is reserved either before, and then the next connect waits for its
    // result, or not at all. A request relies on three rules, see ZWaveDevice.GetNode:
    // - A device is added while it is set only by NodeAdded, so its node is already in the controller's Nodes.
    // - Within one controller, an ID always means the same node.
    // - Devices are removed only while it is null.
    private ZWaveController? _controller;

    /// <summary>Gets or sets a test hook that runs under the dispatch lock once the devices of a new connection are bound.</summary>
    internal Action<ZWaveController>? DevicesBound { get; set; }

    /// <summary>Gets the delay before the next connect after the given number of failures in a row: 3 s, doubled per failure, at most 5 minutes.</summary>
    internal static TimeSpan GetReconnectDelay(int failureCount)
    {
        var delay = InitialReconnectDelay * Math.Pow(2, Math.Clamp(failureCount - 1, 0, 16));
        return delay < MaximumReconnectDelay ? delay : MaximumReconnectDelay;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var failureCount = 0;
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                using var attemptCancellation = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                var settings = BeginAttempt(attemptCancellation);
                try
                {
                    failureCount = await RunAttemptAsync(settings, failureCount, attemptCancellation.Token);
                }
                catch (OperationCanceledException) when (attemptCancellation.IsCancellationRequested && !stoppingToken.IsCancellationRequested)
                {
                    // The configuration changed or a reconnect was requested: connect again at once.
                    failureCount = 0;
                }
                finally
                {
                    EndAttempt();
                    await CompleteDisconnectAsync(stoppingToken);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Stopped.
        }
        finally
        {
            TryRun(() => IsConnected = false);
            SetStatus(ServiceStatus.Stopped, null);
        }
    }

    // Connects, runs the connection until it fails, and waits for the backoff; returns the failure count for the next attempt.
    private async Task<int> RunAttemptAsync(ZWaveHubSettings settings, int failureCount, CancellationToken cancellationToken)
    {
        if (settings.Error is { } error)
        {
            SetStatus(ServiceStatus.Error, error);
            await WaitForConfigurationChangeAsync(cancellationToken);
        }

        ZWaveController? controller = null;
        try
        {
            SetStatus(ServiceStatus.Starting, null);
            var appliesConfigurations = settings.HomeId is null || ConnectedHomeId is null || ConnectedHomeId == settings.HomeId;
            // Before the transport is created, so that a failed or canceled request leaves none behind.
            var nodeCache = await CreateNodeCacheAsync(cancellationToken);
            controller = await ZWaveController.ConnectAsync(
                TransportFactory(settings),
                settings.CreateOptions(appliesConfigurations, nodeCache, TimeProvider),
                _loggerFactory,
                cancellationToken);

            if (await RunConnectionAsync(controller, settings, appliesConfigurations, cancellationToken))
            {
                return 0;
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            failureCount = IsConnected ? 1 : failureCount + 1;
            var failures = failureCount;
            TryRun(() => _logger.LogWarning(exception, "The Z-Wave connection failed ({FailureCount} in a row); connecting again in {Delay}.", failures, GetReconnectDelay(failures)));
            SetStatus(ServiceStatus.Error, exception.Message);
        }
        finally
        {
            await DisconnectAsync(controller);
        }

        await Task.Delay(GetReconnectDelay(failureCount), TimeProvider, cancellationToken);
        return failureCount;
    }

    // Ends only by cancellation: a configuration change or the stop.
    private static Task WaitForConfigurationChangeAsync(CancellationToken cancellationToken) =>
        Task.Delay(Timeout.Infinite, cancellationToken);

    // Returns true when the hub must connect again at once with other active nodes; otherwise runs until the connection fails.
    private async Task<bool> RunConnectionAsync(ZWaveController controller, ZWaveHubSettings settings, bool appliesConfigurations, CancellationToken cancellationToken)
    {
        var matches = settings.HomeId is null || settings.HomeId == controller.HomeId;
        if (ConnectedHomeId is { } previousHomeId && previousHomeId != controller.HomeId)
        {
            // Another stick or a reset one: its node IDs name other nodes, so no device of the old network may serve them.
            RemoveDevices();
        }

        ConnectedHomeId = controller.HomeId;
        if (matches != appliesConfigurations && !settings.HiddenNodeIds.IsEmpty)
        {
            // The connect read only the controller's memory, and the interview has not started, so no node got a frame.
            _logger.LogInformation("The stick belongs to another network than at the last connect; connecting again with the nodes this network makes active.");
            return true;
        }

        UpdateControllerState(controller);
        lock (_dispatchLock)
        {
            // Subscribed first, so that an event the SDK raises meanwhile waits for the lock and then finds its device bound.
            Subscribe(controller);
            BindDevices(controller, matches ? settings.HiddenNodeIds : []);
            DevicesBound?.Invoke(controller);
        }

        if (settings.HomeId is null)
        {
            // After the bind, so that no event is lost while the configuration is written.
            await AdoptHomeIdAsync(controller.HomeId, cancellationToken);
        }

        // Started before the controller is published, so that an operation never finds the interview not started; the
        // handlers it raises meanwhile only wait for the dispatch lock, which is free here.
        controller.StartInterview();
        Volatile.Write(ref _controller, controller);
        TryRun(() => IsConnected = true);
        SetStatus(ServiceStatus.Running, matches ? null : HomeIdMismatchMessage);
        Operations.OnConnected();

        await controller.Completion.WaitAsync(cancellationToken);
        throw new ZWaveConnectionException("The Z-Wave connection ended.");
    }

    // The message first, so that a reader that sees the status also sees its message.
    private void SetStatus(ServiceStatus status, string? message)
    {
        TryRun(() => StatusMessage = message);
        TryRun(() => Status = status);
    }

    private void UpdateControllerState(ZWaveController controller)
    {
        Manufacturer = ZWaveDeviceDatabase.GetManufacturerName(controller.ManufacturerId);
        Model = controller.Nodes.TryGetValue(controller.OwnNodeId, out var ownNode) ? ownNode.DeviceDescription?.Label : null;
        ProductCode = ZWaveFormatting.FormatProductCode(controller.ManufacturerId, controller.ProductType, controller.ProductId);
        SoftwareVersion = controller.SerialApiVersion;
        LibraryVersion = controller.LibraryVersion;
    }

    // The handlers are unsubscribed before the controller is disposed; after DisposeAsync returned, the dispatch loop has
    // ended and no handler runs anymore.
    private async Task DisconnectAsync(ZWaveController? controller)
    {
        if (controller is null)
        {
            return;
        }

        lock (_attemptLock)
        {
            Volatile.Write(ref _controller, null);
        }

        // Observers must not prevent the disposal, which stops adding and removing.
        Unsubscribe(controller);
        TryRun(() => IsConnected = false);
        Operations.RefreshState();
        try
        {
            await controller.DisposeAsync();
        }
        catch (Exception exception)
        {
            TryRun(() => _logger.LogWarning(exception, "Disposing the Z-Wave controller failed."));
        }
    }

    // After a disconnect, before the next connect: waits until the result of an operation on the old connection was handled,
    // and then removes the device and the saved data of the node it removed. A save that takes too long goes on, also when
    // the hub stops.
    private async Task CompleteDisconnectAsync(CancellationToken stoppingToken)
    {
        if (await Operations.CompleteDisconnectAsync() is not { } removed)
        {
            return;
        }

        RemoveDevice(removed.NodeId);
        lock (_attemptLock)
        {
            if (!TryDeleteDeviceConfiguration(removed.HomeId, removed.NodeId))
            {
                return;
            }
        }

        try
        {
            if (!await SaveDeletionAsync(removed.NodeId).WaitAsync(stoppingToken))
            {
                Operations.OnDeletionNotSaved();
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Stopped.
        }
    }

    // Only from the run loop: the first request writes the configuration to save the folder id, which must not be awaited
    // while the configuration is applied.
    private async Task<JsonFileNodeCache?> CreateNodeCacheAsync(CancellationToken cancellationToken)
    {
        var dataDirectory = await this.GetDataDirectoryAsync(cancellationToken);
        return dataDirectory is null ? null : new JsonFileNodeCache(Path.Combine(dataDirectory, "NodeCache"));
    }
}
