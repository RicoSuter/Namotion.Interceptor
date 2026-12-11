using Microsoft.Extensions.Logging;
using Namotion.Devices.Shelly.Authentication;
using Namotion.Devices.Shelly.Model;

namespace Namotion.Devices.Shelly.Scripts;

/// <summary>
/// The scripts that a <see cref="ShellyDevice"/> creates, updates and runs on the device for its settings: their
/// subjects, their synchronization and their status.
/// </summary>
internal sealed class ShellyManagedScripts
{
    private static readonly Version BluetoothRelayMinimumFirmwareVersion = new(1, 5, 0);

    private readonly ShellyDevice _device;
    private readonly Lock _updateLock;
    private readonly ILogger _logger;
    private readonly ManagedScript[] _managedScripts = CreateManagedScripts();

    public ShellyManagedScripts(ShellyDevice device, Lock updateLock, ILogger logger)
    {
        _device = device;
        _updateLock = updateLock;
        _logger = logger;
    }

    /// <summary>
    /// Creates or removes the managed script subjects to match the settings; a script whose subject changed is due for
    /// synchronization again.
    /// </summary>
    public void UpdateSubjects()
    {
        // Runs only on the device's ExecuteAsync loop, which also runs the synchronization, so a subject never changes
        // while a synchronization runs. A caller on another thread would let a finishing sync mark a changed script as
        // synchronized.
        lock (_updateLock)
        {
            foreach (var managedScript in _managedScripts)
            {
                var isEnabled = managedScript.IsEnabled(_device);
                if (isEnabled == (managedScript.GetSubject(_device) != null))
                    continue;

                managedScript.SetSubject(_device, isEnabled ? new ShellyScript(managedScript.Title) : null);
                managedScript.IsSynchronized = false;
                managedScript.NextSynchronization = DateTimeOffset.MinValue;
            }
        }
    }

    public bool IsSynchronizationDue
    {
        get
        {
            lock (_updateLock)
            {
                var now = DateTimeOffset.UtcNow;
                foreach (var managedScript in _managedScripts)
                {
                    if (!managedScript.IsSynchronized && now >= managedScript.NextSynchronization)
                        return true;
                }

                return false;
            }
        }
    }

    /// <summary>
    /// Synchronizes the managed scripts that are due: installs those that have a subject and removes the others, so a
    /// setting written without <see cref="ShellyDevice.ApplyConfigurationAsync"/> takes effect only once
    /// <see cref="UpdateSubjects"/> runs at the next apply or reconnect. A script is synchronized once per connection,
    /// and a failed one is retried after <see cref="ShellyDevice.RetryInterval"/> without the others. A transport failure,
    /// also one of the authentication, ends the round for all of them. Never throws except on cancellation, so a failing
    /// synchronization does not disconnect.
    /// Sends nothing when <paramref name="authentication"/> no longer matches the host address and password.
    /// </summary>
    /// <param name="client">The HTTP client of the connection, for the reads without a password.</param>
    /// <param name="authentication">The authentication of the connection, which sends every script request and provides the firmware version.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    public async Task SynchronizeAsync(
        HttpClient client, ShellyAuthentication authentication, CancellationToken cancellationToken)
    {
        // A host or password applied while the poll ran must not get one more round with the old one. The rounds stay
        // due for the reconnect that the change causes.
        if (!authentication.Matches(_device.HostAddress, _device.Password))
            return;

        var installs = new List<(ManagedScript ManagedScript, ShellyScript Subject)>();
        var removals = new List<ManagedScript>();
        lock (_updateLock)
        {
            var now = DateTimeOffset.UtcNow;
            foreach (var managedScript in _managedScripts)
            {
                if (managedScript.IsSynchronized || now < managedScript.NextSynchronization)
                    continue;

                var subject = managedScript.GetSubject(_device);
                if (subject == null)
                {
                    removals.Add(managedScript);
                }
                else if (managedScript.GetUnsupportedMessage(_device, authentication) is { } unsupportedMessage)
                {
                    subject.ApplySyncResult(new ShellyScriptSyncResult(ShellyScriptState.Unsupported, null, unsupportedMessage));
                    managedScript.IsSynchronized = true;
                    managedScript.IsFailing = false;
                }
                else
                {
                    installs.Add((managedScript, subject));
                }
            }
        }

        if (installs.Count == 0 && removals.Count == 0)
            return;

        var rpc = new ShellyRpcClient(authentication, client);
        IReadOnlyList<ShellyDeviceScript>? scripts = null;
        Exception? failure = null;
        try
        {
            scripts = await ShellyScriptSynchronizer.ListAsync(rpc, cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            failure = exception;
        }

        // After a failed list or a transport failure, the remaining scripts fail without a request, so an unreachable
        // device costs one timeout per sync and not one per script.
        // Removals run last: the scripts are listed once, so an install after a removal would read a deleted script.
        foreach (var (managedScript, subject) in installs)
        {
            if (failure is null)
                failure = await InstallScriptAsync(rpc, managedScript, subject, scripts, cancellationToken);
            else
                OnInstallFailed(managedScript, subject, failure);
        }

        foreach (var managedScript in removals)
        {
            if (failure is null)
                failure = await RemoveScriptAsync(rpc, managedScript, scripts, cancellationToken);
            else
                OnScriptSynchronizationFailed(managedScript, failure, failure.Message, isInstalling: false);
        }
    }

    /// <returns>The exception of a transport failure, or null.</returns>
    private async Task<Exception?> InstallScriptAsync(
        ShellyRpcClient rpc, ManagedScript managedScript, ShellyScript subject, IReadOnlyList<ShellyDeviceScript>? scripts,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await ShellyScriptSynchronizer.InstallAsync(rpc, managedScript.Definition, scripts, cancellationToken);

            // One lock section, so a full status parsed in between cannot have its missing-script reset overwritten.
            lock (_updateLock)
            {
                subject.ApplySyncResult(result);
                if (result.State != ShellyScriptState.Failed)
                    managedScript.IsSynchronized = true;
            }

            if (result.State == ShellyScriptState.Failed)
                OnScriptSynchronizationFailed(managedScript, null, result.Message, isInstalling: true);
            else
                managedScript.IsFailing = false;

            return null;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            OnInstallFailed(managedScript, subject, exception);
            return IsTransportFailure(exception) ? exception : null;
        }
    }

    /// <returns>The exception of a transport failure, or null.</returns>
    private async Task<Exception?> RemoveScriptAsync(
        ShellyRpcClient rpc, ManagedScript managedScript, IReadOnlyList<ShellyDeviceScript>? scripts, CancellationToken cancellationToken)
    {
        try
        {
            await ShellyScriptSynchronizer.RemoveAsync(rpc, managedScript.Definition, scripts, cancellationToken);
            lock (_updateLock)
            {
                managedScript.IsSynchronized = true;
            }

            managedScript.IsFailing = false;
            return null;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            OnScriptSynchronizationFailed(managedScript, exception, exception.Message, isInstalling: false);
            return IsTransportFailure(exception) ? exception : null;
        }
    }

    // The caller's filter already excludes a canceled stopping token, so a cancellation here is an HttpClient timeout.
    private static bool IsTransportFailure(Exception exception) =>
        exception is HttpRequestException or OperationCanceledException;

    private void OnInstallFailed(ManagedScript managedScript, ShellyScript subject, Exception exception)
    {
        lock (_updateLock)
        {
            subject.ApplySyncFailure(exception.Message);
        }

        OnScriptSynchronizationFailed(managedScript, exception, exception.Message, isInstalling: true);
    }

    private void OnScriptSynchronizationFailed(ManagedScript managedScript, Exception? exception, string? message, bool isInstalling)
    {
        lock (_updateLock)
        {
            managedScript.NextSynchronization = DateTimeOffset.UtcNow + _device.RetryInterval;
        }

        // A failed removal is always debug, so a device that never had the feature on gets no new warnings, and it does
        // not count for the streak. Only the first install failure of a streak is a warning, so a persistent failure
        // does not log one per retry.
        var logLevel = isInstalling && !managedScript.IsFailing ? LogLevel.Warning : LogLevel.Debug;
        _logger.Log(logLevel, exception,
            "Shelly device {HostAddress} synchronization of the script '{ScriptName}' failed ({Message}), retrying after {RetryInterval}",
            _device.HostAddress, managedScript.Definition.Name, message, _device.RetryInterval);

        if (isInstalling)
            managedScript.IsFailing = true;
    }

    /// <summary>
    /// Applies the script statuses of a poll or a WebSocket notification. A managed script that a complete status does not
    /// report is marked missing. The caller holds the update lock.
    /// </summary>
    public void ApplyStatus(List<(int index, ShellyScriptStatus status)>? scriptData, bool isPartialUpdate, bool isCompleteStatus)
    {
        foreach (var managedScript in _managedScripts)
        {
            var script = managedScript.GetSubject(_device);
            if (script?.ScriptId is not { } scriptId ||
                script.State is not (ShellyScriptState.Running or ShellyScriptState.Stopped))
            {
                continue;
            }

            var isFound = false;
            if (scriptData != null)
            {
                foreach (var (index, status) in scriptData)
                {
                    if (index == scriptId)
                    {
                        script.ApplyStatus(status.IsRunning, status.Errors, isPartialUpdate);
                        isFound = true;
                        break;
                    }
                }
            }

            if (!isFound && isCompleteStatus)
            {
                script.MarkMissing();
                managedScript.IsSynchronized = false;
                managedScript.NextSynchronization = DateTimeOffset.UtcNow + _device.RetryInterval;
            }
        }
    }

    /// <summary>
    /// Resets the synchronization of every script. The caller holds the update lock.
    /// </summary>
    public void Reset()
    {
        foreach (var managedScript in _managedScripts)
        {
            managedScript.IsSynchronized = false;
            managedScript.NextSynchronization = DateTimeOffset.MinValue;
            managedScript.GetSubject(_device)?.Reset();
        }
    }

    private static ManagedScript[] CreateManagedScripts() =>
    [
        new ManagedScript(
            ShellyScriptDefinition.PhaseNettedEnergy,
            "Phase netted energy script",
            static device => device.IsPhaseNettedEnergyScriptEnabled,
            static device => device.PhaseNettedEnergyScript,
            static (device, script) => device.PhaseNettedEnergyScript = script,
            static (device, _) => device.StatusMapper.HasEnergyData
                ? null
                : "Requires a Pro 3EM in the triphase profile (the device has no emdata:0 component)"),
        new ManagedScript(
            ShellyScriptDefinition.BluetoothRelay,
            "Bluetooth relay script",
            static device => device.IsBluetoothRelayEnabled,
            static device => device.BluetoothRelayScript,
            static (device, script) => device.BluetoothRelayScript = script,
            static (device, authentication) => GetBluetoothRelayUnsupportedMessage(device.StatusMapper.HasBluetooth, authentication.FirmwareVersion))
    ];

    /// <summary>
    /// Gets why a device cannot run the Bluetooth relay script, or null when it can.
    /// </summary>
    /// <param name="hasBluetooth">Whether the full status had a <c>ble</c> component.</param>
    /// <param name="firmwareVersion">The firmware version as the connection parsed it, or null when unknown.</param>
    internal static string? GetBluetoothRelayUnsupportedMessage(bool hasBluetooth, Version? firmwareVersion)
    {
        if (!hasBluetooth)
            return "The device has no Bluetooth";
        if (firmwareVersion is null)
            return "The firmware version is unknown";
        return firmwareVersion < BluetoothRelayMinimumFirmwareVersion ? "Requires firmware 1.5.0 or newer" : null;
    }

    /// <summary>
    /// A managed script with its setting, subject and support check, and its synchronization state on the current connection.
    /// </summary>
    private sealed class ManagedScript(
        ShellyScriptDefinition definition,
        string title,
        Func<ShellyDevice, bool> isEnabled,
        Func<ShellyDevice, ShellyScript?> getSubject,
        Action<ShellyDevice, ShellyScript?> setSubject,
        Func<ShellyDevice, ShellyAuthentication, string?> getUnsupportedMessage)
    {
        public ShellyScriptDefinition Definition { get; } = definition;

        /// <summary>Gets the title of the script subject.</summary>
        public string Title { get; } = title;

        // Guarded by _updateLock.
        public bool IsSynchronized { get; set; }

        // Guarded by _updateLock.
        public DateTimeOffset NextSynchronization { get; set; }

        // Polling loop only: whether the last install failed, so the next failure is logged at debug.
        public bool IsFailing { get; set; }

        public bool IsEnabled(ShellyDevice device) => isEnabled(device);

        public ShellyScript? GetSubject(ShellyDevice device) => getSubject(device);

        public void SetSubject(ShellyDevice device, ShellyScript? subject) => setSubject(device, subject);

        /// <summary>Gets why the device cannot run the script, or null when it can. Called under _updateLock.</summary>
        public string? GetUnsupportedMessage(ShellyDevice device, ShellyAuthentication authentication) =>
            getUnsupportedMessage(device, authentication);
    }
}
