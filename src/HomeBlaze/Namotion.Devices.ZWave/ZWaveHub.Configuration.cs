using HomeBlaze.Storage.Abstractions;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Tracking.Parent;

namespace Namotion.Devices.ZWave;

public partial class ZWaveHub
{
    private readonly Lock _attemptLock = new();

    // Not disposed: a SemaphoreSlim only needs disposal once its wait handle was used, and this one is only awaited, so a
    // write that still runs after Dispose can release it.
    private readonly SemaphoreSlim _configurationLock = new(1, 1);

    // Guarded by _attemptLock: the settings of the running attempt, and the source that ends the attempt (also its backoff
    // wait) when the configuration changes so that they no longer match. The source is canceled only under the lock and
    // set to null under the lock before it is disposed, so a cancellation never races its disposal.
    private ZWaveHubSettings? _attemptSettings;
    private CancellationTokenSource? _attemptCancellation;

    /// <summary>
    /// Applies the configuration: a changed name applies at once; a changed connection, SDK option, home ID or hidden
    /// device ends the current connection attempt, also its backoff wait, and connects again at once. Returns without
    /// waiting for the reconnect.
    /// </summary>
    public Task ApplyConfigurationAsync(CancellationToken cancellationToken)
    {
        var settings = ZWaveHubSettings.From(this);
        lock (_attemptLock)
        {
            if (_attemptCancellation is { } attemptCancellation && settings != _attemptSettings)
            {
                // Asynchronously, so that the background service does not continue (and open the port) on this thread.
                _ = attemptCancellation.CancelAsync();
            }
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Stops the background service without waiting for it, and disposes the devices once it ended, as a handler that still
    /// runs may create a component until the SDK controller is disposed.
    /// </summary>
    public override void Dispose()
    {
        base.Dispose();
        if (ExecuteTask is { IsCompleted: false } executeTask)
        {
            executeTask.ContinueWith(static (_, state) => ((ZWaveHub)state!).DisposeDevices(), this, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }
        else
        {
            DisposeDevices();
        }

        GC.SuppressFinalize(this);
    }

    private void DisposeDevices()
    {
        foreach (var device in Devices.Values)
        {
            device.Dispose();
        }
    }

    /// <summary>
    /// Replaces the configuration of one device (removes it when it is empty), writes the hub's configuration and applies
    /// it. Concurrent updates are applied one at a time.
    /// </summary>
    /// <returns>Whether a configuration writer stored the configuration.</returns>
    internal async Task<bool> UpdateDeviceConfigurationAsync(int nodeId, ZWaveDeviceConfiguration? configuration, CancellationToken cancellationToken)
    {
        bool isWritten;
        await _configurationLock.WaitAsync(cancellationToken);
        try
        {
            var configurations = new Dictionary<int, ZWaveDeviceConfiguration>(DeviceConfigurations);
            if (configuration is null || configuration.IsEmpty)
            {
                configurations.Remove(nodeId);
            }
            else
            {
                configurations[nodeId] = configuration;
            }

            DeviceConfigurations = configurations;
            isWritten = await TryWriteConfigurationAsync(cancellationToken);
        }
        finally
        {
            _configurationLock.Release();
        }

        await ApplyConfigurationAsync(cancellationToken);
        return isWritten;
    }

    // Takes the settings under the lock, so that a configuration applied meanwhile is either read here or cancels the attempt.
    private ZWaveHubSettings BeginAttempt(CancellationTokenSource attemptCancellation)
    {
        lock (_attemptLock)
        {
            var settings = ZWaveHubSettings.From(this);
            _attemptSettings = settings;
            _attemptCancellation = attemptCancellation;
            return settings;
        }
    }

    private void EndAttempt()
    {
        lock (_attemptLock)
        {
            _attemptCancellation = null;
        }
    }

    // Adopts the home ID of the stick when none is configured, and writes the configuration.
    private async Task AdoptHomeIdAsync(uint homeId, CancellationToken cancellationToken)
    {
        await _configurationLock.WaitAsync(cancellationToken);
        try
        {
            if (HomeId is not null)
            {
                // Configured meanwhile: applying it reconnects with the configured home ID.
                return;
            }

            HomeId = homeId;
            lock (_attemptLock)
            {
                // The adopted home ID belongs to this connection, so applying it must not reconnect.
                _attemptSettings = _attemptSettings is { } attemptSettings ? attemptSettings with { HomeId = homeId } : null;
            }

            await TryWriteConfigurationAsync(cancellationToken);
        }
        finally
        {
            _configurationLock.Release();
        }
    }

    // Callers hold _configurationLock.
    private async Task<bool> TryWriteConfigurationAsync(CancellationToken cancellationToken)
    {
        var writer = this.TryGetFirstParent<IConfigurationWriter>();
        if (writer is null)
        {
            return false;
        }

        try
        {
            return await writer.WriteConfigurationAsync(this, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(exception, "Writing the configuration of the Z-Wave hub failed.");
            return false;
        }
    }
}
