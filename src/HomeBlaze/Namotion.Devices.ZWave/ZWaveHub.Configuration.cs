using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Storage.Abstractions;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Tracking.Parent;

namespace Namotion.Devices.ZWave;

public partial class ZWaveHub
{
    /// <summary>How long a reconnect waits until a deletion is saved.</summary>
    internal static readonly TimeSpan ConfigurationSaveTimeout = TimeSpan.FromSeconds(10);

    // Held for every change of DeviceConfigurations by the hub, only for the change in memory, so it can't wait for a slow
    // save. An observer of a property that is changed under it runs under it as well. Nothing is awaited under it, and
    // _dispatchLock is never taken under it, as a handler that holds _dispatchLock may take this one.
    private readonly Lock _attemptLock = new();

    // Not disposed: a SemaphoreSlim only needs disposal once its wait handle was used, and this one is only awaited, so a
    // write that still runs after Dispose can release it.
    private readonly SemaphoreSlim _configurationLock = new(1, 1);

    // Guarded by _attemptLock: the settings of the running attempt, and the source that ends the attempt (also its backoff
    // wait) when the configuration changes so that they no longer match. Its cancellation is requested only under the lock
    // while it is current, and it is set to null under the lock before it is disposed, so it is never canceled once
    // disposed; the callbacks of CancelAsync run on the thread pool and may still run after the disposal, which a
    // CancellationTokenSource allows.
    private ZWaveHubSettings? _attemptSettings;
    private CancellationTokenSource? _attemptCancellation;

    // Guarded by _attemptLock: how often the configuration of a node ID was deleted because the ID means another device or
    // none since then; 0 for an ID that is not in it.
    private readonly Dictionary<int, long> _configurationVersions = [];

    private volatile bool _isDisposed;

    /// <summary>
    /// Applies the configuration: a changed name applies at once; a changed connection, SDK option, home ID or hidden
    /// device ends the current connection attempt, also its backoff wait, and connects again at once, or once a running
    /// operation that adds or removes a device ended. Returns without waiting for the reconnect.
    /// </summary>
    public Task ApplyConfigurationAsync(CancellationToken cancellationToken)
    {
        lock (_attemptLock)
        {
            // Under the lock, so that a home ID being adopted is either not read yet or read with its attempt settings.
            var settings = ZWaveHubSettings.From(this);
            if (_attemptCancellation is not null && settings != _attemptSettings && !Operations.TryRememberReconnect())
            {
                CancelAttempt();
            }
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Ends the current connection or its backoff wait and connects again at once, with the failure count reset, which reads
    /// the stick's node list again, so that a node included or excluded with another tool appears or disappears. The devices
    /// and components of the nodes that stay are kept. Returns without waiting for the reconnect; does nothing while the hub
    /// is not running.
    /// </summary>
    /// <exception cref="InvalidOperationException">A device is added or removed.</exception>
    [Operation(Title = "Reconnect", Description = "Closes the connection to the stick and connects again at once, which reads the node list again, for example after a device was added with another tool.", Icon = "Sync", Position = 1)]
    public Task ReconnectAsync(CancellationToken cancellationToken)
    {
        lock (_attemptLock)
        {
            Operations.ThrowIfRunning();
            CancelAttempt();
        }

        return Task.CompletedTask;
    }

    /// <summary>Under the attempt lock: gets whether no attempt runs or it is being canceled, so that its connection ends.</summary>
    internal bool IsAttemptEnding => _attemptCancellation is not { IsCancellationRequested: false };

    /// <summary>
    /// Under the attempt lock: ends the current attempt, also its backoff wait, so that the hub connects again at once.
    /// Asynchronously, so that the background service does not continue (and open the port) on this thread.
    /// </summary>
    internal void CancelAttempt() => _ = _attemptCancellation?.CancelAsync();

    /// <summary>Starts the background service, which connects and reconnects to the stick until it is stopped.</summary>
    /// <exception cref="ObjectDisposedException">The hub is disposed.</exception>
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        return base.StartAsync(cancellationToken);
    }

    /// <summary>
    /// Stops the background service without waiting for it, and disposes the devices once it ended, as a handler that still
    /// runs may create a component until the SDK controller is disposed.
    /// </summary>
    public override void Dispose()
    {
        _isDisposed = true;
        base.Dispose();
        Operations.Dispose();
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
    /// <exception cref="InvalidOperationException">The device is no longer part of the hub, or the stick belongs to another network than the configured one.</exception>
    internal async Task<bool> UpdateDeviceConfigurationAsync(ZWaveDevice device, ZWaveDeviceConfiguration configuration, CancellationToken cancellationToken)
    {
        bool isWritten;
        await _configurationLock.WaitAsync(cancellationToken);
        try
        {
            // The home ID first: the hub connects without this lock and removes the devices of another network before it
            // sets the home ID of the stick. A home ID that matches therefore means that they are gone. The other way
            // around, the stick could be replaced between the checks, and the old device would pass both.
            if (IsHomeIdMismatch)
            {
                throw new InvalidOperationException("The stick belongs to another network than the configured one, so the device configuration cannot be changed.");
            }

            device.ThrowIfNotInHub();
            lock (_attemptLock)
            {
                // In one step with the change, as the hub can remove the device and delete its configuration after the check.
                if (device.ConfigurationVersion != GetDeviceConfigurationVersion(device.NodeId))
                {
                    throw new InvalidOperationException($"Device {device.NodeId} is no longer part of the hub.");
                }

                DeviceConfigurations = Merge(DeviceConfigurations, [KeyValuePair.Create<int, ZWaveDeviceConfiguration?>(device.NodeId, configuration)]);
            }

            isWritten = await TryWriteConfigurationAsync(cancellationToken);
        }
        finally
        {
            _configurationLock.Release();
        }

        await ApplyConfigurationAsync(cancellationToken);
        return isWritten;
    }

    /// <summary>
    /// Gets the version of a node ID's configuration. It changes each time the hub deletes this configuration because the
    /// node ID means another device or none since then, but not when the configuration itself is changed.
    /// </summary>
    public long GetDeviceConfigurationVersion(int nodeId)
    {
        lock (_attemptLock)
        {
            return _configurationVersions.GetValueOrDefault(nodeId);
        }
    }

    /// <summary>
    /// Applies changes onto the current device configurations: each change replaces the configuration of its node ID, and a
    /// null or empty one removes it; the configurations of the other node IDs stay as they are, also when a device saved
    /// its own meanwhile. A change with another version than the current one is not applied, as it was made for another
    /// device. Waits for a device configuration that is being written, and neither writes nor applies the configuration,
    /// which the caller does, as the hub's edit form does when it is saved.
    /// </summary>
    /// <returns>The node IDs whose changes were not applied, in ascending order.</returns>
    public async Task<IReadOnlyList<int>> MergeDeviceConfigurationsAsync(IReadOnlyDictionary<int, ZWaveDeviceConfigurationChange> changes, CancellationToken cancellationToken)
    {
        await _configurationLock.WaitAsync(cancellationToken);
        try
        {
            lock (_attemptLock)
            {
                var current = changes.ToLookup(change => change.Value.Version == GetDeviceConfigurationVersion(change.Key));
                DeviceConfigurations = Merge(DeviceConfigurations, current[true].Select(change => KeyValuePair.Create(change.Key, change.Value.Configuration)));
                return [.. current[false].Select(change => change.Key).Order()];
            }
        }
        finally
        {
            _configurationLock.Release();
        }
    }

    /// <summary>
    /// Under the attempt lock: deletes the name and hidden setting of a node ID in memory, without a reconnect, so that
    /// neither they nor a change of them that started before apply to the next device with the ID. Returns whether they
    /// were deleted. This is only allowed when the home ID of the operation is still the stick's, or the last stick's when
    /// disconnected, and the configured one is the same or empty.
    /// </summary>
    internal bool TryDeleteDeviceConfiguration(uint homeId, int nodeId)
    {
        if (ConnectedHomeId != homeId || (HomeId is not null && HomeId != homeId))
        {
            return false;
        }

        _configurationVersions[nodeId] = _configurationVersions.GetValueOrDefault(nodeId) + 1;

        // The attempt settings first, as an observer of the configurations may apply the configuration on this thread.
        _attemptSettings = _attemptSettings is { } attemptSettings
            ? attemptSettings with { HiddenNodeIds = attemptSettings.HiddenNodeIds.RemoveAll(hiddenNodeId => hiddenNodeId == nodeId) }
            : null;
        TryRun(() => DeviceConfigurations = Merge(DeviceConfigurations, [KeyValuePair.Create<int, ZWaveDeviceConfiguration?>(nodeId, null)]));
        return !DeviceConfigurations.ContainsKey(nodeId);
    }

    /// <summary>
    /// Saves the configuration after a deletion, off this thread. Returns whether it was saved within
    /// <see cref="ConfigurationSaveTimeout"/>, and otherwise logs a Warning. A slow save goes on, and is never canceled.
    /// </summary>
    internal async Task<bool> SaveDeletionAsync(int nodeId)
    {
        try
        {
            if (await Task.Run(SaveConfigurationAsync, CancellationToken.None).WaitAsync(ConfigurationSaveTimeout, TimeProvider, CancellationToken.None))
            {
                return true;
            }
        }
        catch (TimeoutException)
        {
            // Logged like a failure, as it's not known whether the save succeeds later.
        }

        TryRun(() => _logger.LogWarning("Saving the deleted name and hidden setting of node {NodeId} failed or takes too long, so they can come back for a new device after a restart.", nodeId));
        return false;
    }

    private async Task<bool> SaveConfigurationAsync()
    {
        await _configurationLock.WaitAsync(CancellationToken.None);
        try
        {
            return await TryWriteConfigurationAsync(CancellationToken.None);
        }
        finally
        {
            _configurationLock.Release();
        }
    }

    private static Dictionary<int, ZWaveDeviceConfiguration> Merge(
        Dictionary<int, ZWaveDeviceConfiguration> configurations,
        IEnumerable<KeyValuePair<int, ZWaveDeviceConfiguration?>> changes)
    {
        var merged = new Dictionary<int, ZWaveDeviceConfiguration>(configurations);
        foreach (var (nodeId, configuration) in changes)
        {
            if (configuration is null || configuration.IsEmpty)
            {
                merged.Remove(nodeId);
            }
            else
            {
                merged[nodeId] = configuration;
            }
        }

        return merged;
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

            lock (_attemptLock)
            {
                // The adopted home ID belongs to this connection, so applying it must not reconnect: the attempt settings
                // take it first, as an observer of the home ID may apply the configuration on this thread.
                _attemptSettings = _attemptSettings is { } attemptSettings ? attemptSettings with { HomeId = homeId } : null;
                HomeId = homeId;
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
            TryRun(() => _logger.LogWarning(exception, "Writing the configuration of the Z-Wave hub failed."));
            return false;
        }
    }
}
