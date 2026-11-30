using HomeBlaze.Abstractions;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor;
using Namotion.ZWave;
using Namotion.ZWave.DeviceDatabase;
using Namotion.ZWave.NodeCache;

namespace Namotion.Devices.ZWave;

public partial class ZWaveHub
{
    internal static readonly TimeSpan InitialReconnectDelay = TimeSpan.FromSeconds(3);
    internal static readonly TimeSpan MaximumReconnectDelay = TimeSpan.FromMinutes(5);

    private const string HomeIdMismatchMessage = "The stick belongs to another network than the configured one, so device names and hidden devices are not applied.";

    // Devices are added and removed only while it is null: a request relies on that, see ZWaveDevice.GetNode.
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
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Stopped.
        }
        finally
        {
            IsConnected = false;
            StatusMessage = null;
            Status = ServiceStatus.Stopped;
        }
    }

    // Connects, runs the connection until it fails, and waits for the backoff; returns the failure count for the next attempt.
    private async Task<int> RunAttemptAsync(ZWaveHubSettings settings, int failureCount, CancellationToken cancellationToken)
    {
        if (settings.Error is { } error)
        {
            // The message first, so that a reader that sees the error status also sees why.
            StatusMessage = error;
            Status = ServiceStatus.Error;
            await WaitForConfigurationChangeAsync(cancellationToken);
        }

        ZWaveController? controller = null;
        try
        {
            StatusMessage = null;
            Status = ServiceStatus.Starting;
            var appliesConfigurations = settings.HomeId is null || ConnectedHomeId is null || ConnectedHomeId == settings.HomeId;
            controller = await ZWaveController.ConnectAsync(
                TransportFactory(settings),
                settings.CreateOptions(appliesConfigurations, CreateNodeCache(), TimeProvider),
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
            _logger.LogWarning(exception, "The Z-Wave connection failed ({FailureCount} in a row); connecting again in {Delay}.", failureCount, GetReconnectDelay(failureCount));
            StatusMessage = exception.Message;
            Status = ServiceStatus.Error;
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
        IsConnected = true;
        StatusMessage = matches ? null : HomeIdMismatchMessage;
        Status = ServiceStatus.Running;

        await controller.Completion.WaitAsync(cancellationToken);
        throw new ZWaveConnectionException("The Z-Wave connection ended.");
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

        Volatile.Write(ref _controller, null);
        Unsubscribe(controller);
        IsConnected = false;
        try
        {
            await controller.DisposeAsync();
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Disposing the Z-Wave controller failed.");
        }
    }

    private JsonFileNodeCache? CreateNodeCache()
    {
        var dataDirectory = ((IInterceptorSubject)this).Context.TryGetService<IDataDirectoryProvider>()?.DataDirectory;
        return dataDirectory is null ? null : new JsonFileNodeCache(Path.Combine(dataDirectory, "ZWave", "NodeCache"));
    }
}
