using System.Collections.Concurrent;
using System.ComponentModel;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.Abstractions.Devices;
using HomeBlaze.Abstractions.Networking;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Namotion.Devices.Shelly.Authentication;
using Namotion.Devices.Shelly.Model;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Devices.Shelly.Bluetooth;
using Namotion.Devices.Shelly.Scripts;
using Namotion.Devices.Shelly.Status;

namespace Namotion.Devices.Shelly;

[Category("Switches")]
[Description("Shelly Gen2 device with dynamic component discovery (switches, covers, energy meters, inputs, temperature sensors, phase netted energy counters) and a Bluetooth relay for BLU devices")]
[DisplayName("Shelly device")]
[SubjectIcon("Hub")]
[InterceptorSubject]
public partial class ShellyDevice : BackgroundService,
    IConfigurable,
    IMonitoredService,
    ITitleProvider,
    IIconProvider,
    ILastUpdatedProvider,
    IConnectionState,
    INetworkAdapter,
    INetworkHost,
    ISoftwareState,
    IDeviceInfo,
    IUptimeState,
    IObservable<ShellyBluetoothAdvertisement>
{
    internal TimeProvider TimeProvider { get; init; } = TimeProvider.System;

    internal ShellyBluetoothRelay BluetoothRelay { get; }

    internal ShellyVirtualEnergyCounters VirtualEnergyCounters { get; }

    internal ShellyStatusMapper StatusMapper { get; }

    // The device sends notifications to one connection per client name: another instance under the same name would take
    // them over. Stable for the subject, so that a reconnect takes over the route of its previous, possibly half-open,
    // connection instead of the device keeping both until that one times out.
    internal string ClientName { get; } = "HomeBlaze-" + RandomNumberGenerator.GetHexString(8, lowercase: true);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<ShellyDevice> _logger;
    private readonly SemaphoreSlim _configChangedSignal = new(0, 1);
    private readonly Lock _updateLock = new();
    private readonly Lock _authenticationLock = new();
    private readonly ConcurrentDictionary<string, int> _commandNumbers = new();

    private static readonly Version BluetoothRelayMinimumFirmwareVersion = new(1, 5, 0);

    private string? _stateHostAddress;
    private ShellyAuthentication? _authentication;
    private bool _isVirtualEnergyCounterReadFailing;

    private readonly ManagedScript[] _managedScripts = CreateManagedScripts();

    [Configuration]
    public partial string Name { get; set; }

    [Configuration]
    public partial string? HostAddress { get; set; }

    [Configuration(IsSecret = true)]
    public partial string? Password { get; set; }

    [Configuration]
    public partial TimeSpan PollingInterval { get; set; }

    [Configuration]
    public partial TimeSpan RetryInterval { get; set; }

    [Configuration]
    [Description("HomeBlaze creates, updates and runs the script 'HomeBlaze: Phase netted energy' on this device. Turning this off deletes the script; the counters it published stay on the device and stop changing.")]
    public partial bool IsPhaseNettedEnergyScriptEnabled { get; set; }

    [Configuration]
    [Description("HomeBlaze creates, updates and runs the script 'HomeBlaze: Bluetooth relay' on this device, which forwards Bluetooth broadcasts of BLU devices. Turning this off deletes the script.")]
    public partial bool IsBluetoothRelayEnabled { get; set; }

    [State(IsDiscrete = true)]
    public partial bool IsConnected { get; internal set; }

    /// <summary>
    /// Gets a value indicating whether the WebSocket for live updates is connected and, with a password, logged in.
    /// Without it, values only change with the next poll.
    /// </summary>
    [State(IsDiscrete = true)]
    public partial bool IsWebSocketConnected { get; internal set; }

    /// <summary>
    /// Gets why the WebSocket is not connected while the device is, or <c>null</c>.
    /// </summary>
    [State]
    public partial string? WebSocketStatusMessage { get; internal set; }

    // Tracked like the next property. Whether the device limited the last poll (429) and still executes commands.
    internal partial bool IsThrottled { get; set; }

    // Tracked, so that the derived properties that read it change when it is fetched or reset.
    internal partial ShellyDeviceInfo? DeviceInfo { get; set; }

    [State(IsDiscrete = true)]
    public partial ServiceStatus Status { get; internal set; }

    [State]
    public partial string? StatusMessage { get; internal set; }

    [State(Position = 950)]
    public partial DateTimeOffset? LastUpdated { get; internal set; }

    [State]
    public partial ShellySwitch[] Switches { get; internal set; }

    [State]
    public partial ShellyCover[] Covers { get; internal set; }

    [State]
    public partial ShellyInput[] Inputs { get; internal set; }

    [State]
    public partial ShellyTemperatureSensor[] TemperatureSensors { get; internal set; }

    [State]
    public partial ShellyEnergyMeter? EnergyMeter { get; internal set; }

    /// <summary>Gets the managed phase netted energy script while <see cref="IsPhaseNettedEnergyScriptEnabled"/> is on, otherwise null.</summary>
    [State]
    public partial ShellyScript? PhaseNettedEnergyScript { get; internal set; }

    /// <summary>Gets the managed Bluetooth relay script while <see cref="IsBluetoothRelayEnabled"/> is on, otherwise null.</summary>
    [State]
    public partial ShellyScript? BluetoothRelayScript { get; internal set; }

    [State(Position = 402)]
    [Category("Device")]
    public partial TimeSpan? Uptime { get; internal set; }
    
    [Derived]
    [State]
    public string? SoftwareVersion => DeviceInfo?.Version;

    [State]
    public partial string? AvailableSoftwareUpdate { get; internal set; }

    [Derived]
    [State]
    public string? MacAddress => DeviceInfo?.Mac;

    [State]
    public partial string? IpAddress { get; internal set; }

    public string? SubnetMask => null;
    public string? Gateway => null;

    [State]
    public partial bool? IsWireless { get; internal set; }

    [State]
    public partial int? SignalStrength { get; internal set; }
    
    [Derived]
    public string? Title => !string.IsNullOrEmpty(Name) ? Name :
        DeviceInfo?.Name ?? DeviceInfo?.Application ?? HostAddress;

    [Derived]
    public string IconName => IsConnected ? "Hub" : "HubOutlined";

    [Derived]
    public string? IconColor => IsConnected ? "Success" : null;
    
    [Derived]
    [State(Position = 400)]
    public string? DeviceName => DeviceInfo?.Name;

    // IDeviceInfo

    [Derived]
    [State]
    public string? Manufacturer => "Shelly";

    [Derived]
    [State]
    public string? Model => DeviceInfo?.Model;

    [Derived]
    [State]
    public string? ProductCode => DeviceInfo?.Application;

    [Derived]
    [State]
    public string? SerialNumber => DeviceInfo?.Mac;

    [Derived]
    [State]
    public string? HardwareRevision => DeviceInfo?.Generation?.ToString();

    [Derived]
    [State(Position = 401)]
    [Category("Device")]
    public int? Generation => DeviceInfo?.Generation;

    public ShellyDevice(IHttpClientFactory httpClientFactory, ILogger<ShellyDevice> logger)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
        BluetoothRelay = new ShellyBluetoothRelay(this, logger);
        VirtualEnergyCounters = new ShellyVirtualEnergyCounters();
        StatusMapper = new ShellyStatusMapper(this, _updateLock, VirtualEnergyCounters);

        Name = string.Empty;
        HostAddress = null;
        Password = null;
        PollingInterval = TimeSpan.FromSeconds(15);
        RetryInterval = TimeSpan.FromSeconds(30);
        IsPhaseNettedEnergyScriptEnabled = false;
        IsBluetoothRelayEnabled = false;

        IsConnected = false;
        IsWebSocketConnected = false;
        WebSocketStatusMessage = null;
        IsThrottled = false;
        Status = ServiceStatus.Stopped;
        StatusMessage = null;
        LastUpdated = null;
        Switches = [];
        Covers = [];
        Inputs = [];
        TemperatureSensors = [];
        EnergyMeter = null;
        PhaseNettedEnergyScript = null;
        BluetoothRelayScript = null;
        Uptime = null;
        IpAddress = null;
        IsWireless = null;
        SignalStrength = null;
    }

    /// <summary>
    /// Gets the authentication for the host and the password. The caller also takes the host from it. A password and its
    /// host only change with <see cref="ApplyConfigurationAsync"/>, because the two properties are set one after the other
    /// and a password must never be used for the wrong host. Without a password, a changed host applies at once.
    /// </summary>
    internal ShellyAuthentication GetAuthentication()
    {
        lock (_authenticationLock)
        {
            if (_authentication is null)
                _authentication = new ShellyAuthentication(HostAddress, Password, TimeProvider);
            else if (!_authentication.HasPassword && _authentication.HostAddress != HostAddress)
                _authentication = new ShellyAuthentication(HostAddress, null, TimeProvider);

            return _authentication;
        }
    }

    /// <summary>
    /// Subscribes to every Bluetooth broadcast that this device relays, published on the thread of its WebSocket. An
    /// observer must not block. An observer that throws does not keep the broadcast from the others. The sequence never
    /// completes. A broadcast that is being delivered while the subscription is disposed may still arrive once.
    /// </summary>
    public IDisposable Subscribe(IObserver<ShellyBluetoothAdvertisement> observer) => BluetoothRelay.Subscribe(observer);
    /// <summary>
    /// Sends a request that changes a component. It is never repeated when its outcome is unknown.
    /// </summary>
    /// <param name="component">The component, such as <c>cover:0</c>.</param>
    /// <param name="pathAndQuery">The path and query of the request.</param>
    /// <param name="kind">With a password, a <see cref="ShellyRequestKind.Command"/> is not sent, also not again after a
    /// challenge, once a newer command for the same component was started, so that it cannot start a cover that was
    /// stopped meanwhile.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    internal async Task SendCommandAsync(string component, string pathAndQuery, ShellyRequestKind kind, CancellationToken cancellationToken)
    {
        var number = _commandNumbers.AddOrUpdate(component, 1, (_, current) => current + 1);
        using var response = await GetAuthentication().SendCommandAsync(
            pathAndQuery, kind, kind == ShellyRequestKind.Stop ? null : () => _commandNumbers[component] != number, cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    private HttpClient CreateHttpClient()
    {
        var client = _httpClientFactory.CreateClient();
        client.Timeout = ShellyHttpClient.Timeout;
        return client;
    }

    /// <summary>
    /// Creates or removes the managed script subjects to match the settings; a script whose subject changed is due for
    /// synchronization again.
    /// </summary>
    internal void UpdateScriptSubjects()
    {
        // Runs only on the ExecuteAsync loop, which also runs the synchronization, so a subject never changes while a
        // synchronization runs. A caller on another thread would let a finishing sync mark a changed script as synchronized.
        lock (_updateLock)
        {
            foreach (var managedScript in _managedScripts)
            {
                var isEnabled = managedScript.IsEnabled(this);
                if (isEnabled == (managedScript.GetSubject(this) != null))
                    continue;

                managedScript.SetSubject(this, isEnabled ? new ShellyScript(managedScript.Title) : null);
                managedScript.IsSynchronized = false;
                managedScript.NextSynchronization = DateTimeOffset.MinValue;
            }
        }
    }

    internal bool IsScriptSynchronizationDue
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

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Starts as null after every start, because the password can have changed on the device.
        ShellyAuthentication? connectedAuthentication = null;

        while (!stoppingToken.IsCancellationRequested)
        {
            UpdateScriptSubjects();

            // Another host can be another device (or none); the same host keeps its children and counters.
            var authentication = GetAuthentication();
            var hostAddress = authentication.HostAddress;
            if (hostAddress != _stateHostAddress)
            {
                ResetForConfigurationChange();
                _stateHostAddress = hostAddress;
            }

            if (string.IsNullOrEmpty(hostAddress))
            {
                IsConnected = false;
                Status = ServiceStatus.Stopped;
                StatusMessage = "No host address configured";
                try
                {
                    await _configChangedSignal.WaitAsync(stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                continue;
            }

            try
            {
                Status = ServiceStatus.Starting;
                StatusMessage = "Connecting...";

                using var client = CreateHttpClient();
                await FetchDeviceInfoAsync(client, authentication, stoppingToken);
                authentication.FirmwareVersion = Version.TryParse(SoftwareVersion?.Split('-')[0], out var version) ? version : null;

                // Otherwise a password that was forgotten on the device would look like a protected device.
                if (authentication.HasPassword && DeviceInfo?.IsAuthenticationEnabled == false)
                {
                    await HandlePollFailureAsync(
                        new ShellyAuthenticationException(ShellyAuthenticationException.PasswordNotRequiredMessage), stoppingToken);
                    continue;
                }

                // Gen1 devices do not report "gen".
                if (DeviceInfo?.Generation is null or < 2)
                {
                    Status = ServiceStatus.Error;
                    StatusMessage = "Only Gen2+ Shelly devices are supported";
                    try
                    {
                        await _configChangedSignal.WaitAsync(stoppingToken);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    continue;
                }

                // /shelly needs no password, so only a poll shows whether a password works, also when the device does not
                // report whether it requires one.
                if (authentication.HasPassword || DeviceInfo.IsAuthenticationEnabled == true)
                {
                    if (connectedAuthentication != authentication)
                        IsConnected = false;

                    if (!await TryPollWithAuthenticationAsync(client, authentication, stoppingToken))
                        continue;
                }

                connectedAuthentication = authentication;

                Status = ServiceStatus.Running;
                StatusMessage = null;
                IsConnected = true;

                lock (_updateLock)
                {
                    ResetManagedScripts();
                }

                // Start WebSocket as parallel task alongside polling
                var webSocketClient = new ShellyWebSocketClient(this, _logger);
                var webSocketCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                var webSocketTask = webSocketClient.RunAsync(webSocketCts.Token);

                bool isPollFailed;
                try
                {
                    isPollFailed = await RunPollingLoopAsync(client, authentication, stoppingToken);
                }
                finally
                {
                    await webSocketCts.CancelAsync();
                    try { await webSocketTask; } catch (OperationCanceledException) { }
                    webSocketCts.Dispose();
                    IsWebSocketConnected = false;
                    WebSocketStatusMessage = null;
                }

                // After the WebSocket stopped, so that it does not keep updating a device that is shown as disconnected.
                if (isPollFailed)
                    await WaitAfterPollFailureAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Shelly device {HostAddress} connection failed", HostAddress);
                IsConnected = false;
                IsThrottled = false;
                Status = ServiceStatus.Error;
                StatusMessage = exception.Message;
                ResetState();

                await WaitForConfigurationChangeAsync(RetryInterval, stoppingToken);
            }
        }

        IsThrottled = false;
        Status = ServiceStatus.Stopped;
        StatusMessage = null;
    }

    /// <summary>
    /// Polls until a poll fails, the configuration changes, or the service stops. After a 429, it waits and polls again.
    /// </summary>
    /// <returns><c>true</c> when a poll failed and the caller must wait before it connects again.</returns>
    private async Task<bool> RunPollingLoopAsync(HttpClient client, ShellyAuthentication authentication, CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await PollStatusAsync(client, stoppingToken);
                await ReadVirtualEnergyCountersAsync(client, stoppingToken);
                LastUpdated = DateTimeOffset.UtcNow;

                // Polling continues after a pause for a 429.
                IsThrottled = false;
                Status = ServiceStatus.Running;
                StatusMessage = null;

                if (IsScriptSynchronizationDue)
                    await SynchronizeScriptsAsync(client, authentication, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                ReportPollFailure(exception);
                if (!IsThrottled)
                {
                    lock (_updateLock)
                    {
                        ResetManagedScripts();
                    }

                    return true;
                }

                // Reconnecting the WebSocket would ask the device for yet another challenge.
                if (await WaitAfterPollFailureAsync(stoppingToken))
                    return false;

                continue;
            }

            var pollingInterval = Covers.Any(c => c.IsMoving == true)
                ? TimeSpan.FromSeconds(1)
                : PollingInterval;

            if (await WaitForConfigurationChangeAsync(pollingInterval, stoppingToken))
                return false;
        }

        return false;
    }

    /// <summary>
    /// Polls a device that requires a password once, and waits like after any failed poll when that fails.
    /// </summary>
    /// <returns><c>true</c> when the poll succeeded.</returns>
    private async Task<bool> TryPollWithAuthenticationAsync(
        HttpClient client, ShellyAuthentication authentication, CancellationToken stoppingToken)
    {
        try
        {
            // Without this check, every retry would take one of the few challenges that the device keeps at a time.
            if (!authentication.HasPassword)
                throw new ShellyAuthenticationException(ShellyAuthenticationException.PasswordRequiredMessage);

            await PollStatusAsync(client, stoppingToken);
            return true;
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            await HandlePollFailureAsync(exception, stoppingToken);
            return false;
        }
    }

    private async Task HandlePollFailureAsync(Exception exception, CancellationToken stoppingToken)
    {
        ReportPollFailure(exception);
        await WaitAfterPollFailureAsync(stoppingToken);
    }

    private void ReportPollFailure(Exception exception)
    {
        _logger.LogWarning(exception, "Shelly device {HostAddress} poll failed", HostAddress);

        // Commands are still sent while the device only throttles, and a moving cover must stay stoppable.
        var pause = GetAuthentication().HttpPause;
        IsThrottled = exception is ShellyAuthenticationException { IsThrottled: true } && pause.Rejection is null;
        if (!IsThrottled)
            IsConnected = false;

        Status = ServiceStatus.Error;
        StatusMessage = exception.Message;
    }

    /// <returns><c>true</c> when the configuration changed during the wait.</returns>
    private Task<bool> WaitAfterPollFailureAsync(CancellationToken stoppingToken)
    {
        // Reconnecting at once would loop without pause when /shelly answers but RPC calls fail (e.g. authentication).
        var delay = IsThrottled ? GetAuthentication().HttpPause.Remaining : RetryInterval;
        return WaitForConfigurationChangeAsync(delay, stoppingToken);
    }

    /// <returns><c>true</c> when the configuration changed within <paramref name="timeout"/>.</returns>
    private async Task<bool> WaitForConfigurationChangeAsync(TimeSpan timeout, CancellationToken stoppingToken)
    {
        try
        {
            return await _configChangedSignal.WaitAsync(timeout, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return false;
        }
    }

    private async Task FetchDeviceInfoAsync(
        HttpClient client, ShellyAuthentication authentication, CancellationToken cancellationToken)
    {
        using var response = await authentication.SendOpenAsync(client, "/shelly", cancellationToken);
        response.EnsureSuccessStatusCode();
        DeviceInfo = await response.Content.ReadFromJsonAsync<ShellyDeviceInfo>(cancellationToken);
    }

    private async Task PollStatusAsync(HttpClient client, CancellationToken cancellationToken)
    {
        using var response = await GetAuthentication().SendPollAsync(client, "/rpc/Shelly.GetStatus", cancellationToken);
        response.EnsureSuccessStatusCode();
        var statusJson = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);

        StatusMapper.Apply(statusJson);

        IsConnected = true;
    }

    /// <summary>
    /// Reads the names and values of the virtual energy counters when the device has an energy meter and a read is required.
    /// </summary>
    internal async Task ReadVirtualEnergyCountersAsync(HttpClient client, CancellationToken cancellationToken)
    {
        ShellyEnergyMeter? energyMeter;
        lock (_updateLock)
        {
            energyMeter = EnergyMeter;
            if (energyMeter == null || !VirtualEnergyCounters.IsReadRequired)
                return;
        }

        try
        {
            var numbers = new List<ShellyVirtualNumber>();

            // The first page's revision is recorded: if the configuration changes while paging, the newer revision
            // observed in the next status differs from it and triggers another read.
            var (offset, total, configurationRevision) = await ReadVirtualNumbersPageAsync(client, 0, numbers, cancellationToken);
            while (offset < total)
            {
                var requestedOffset = offset;
                (offset, total, _) = await ReadVirtualNumbersPageAsync(client, offset, numbers, cancellationToken);

                // Requiring progress stops a device that ignores the offset parameter from repeating the same page forever.
                if (offset <= requestedOffset)
                    break;
            }

            lock (_updateLock)
            {
                VirtualEnergyCounters.Apply(numbers, configurationRevision, energyMeter);
            }

            _isVirtualEnergyCounterReadFailing = false;
        }
        catch (HttpRequestException exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            // Firmware without Shelly.GetComponents; reads wait for the next configuration change, so this is logged once per revision.
            _logger.LogWarning(exception, "Shelly device {HostAddress} does not support virtual components, retrying after the next configuration change", HostAddress);
            lock (_updateLock)
            {
                VirtualEnergyCounters.ApplyUnsupported(energyMeter);
            }
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            // Only the first failure of a streak is a warning, so a persistent failure does not log one per poll.
            _logger.Log(_isVirtualEnergyCounterReadFailing ? LogLevel.Debug : LogLevel.Warning, exception,
                "Shelly device {HostAddress} virtual components could not be read, retrying on next poll", HostAddress);
            _isVirtualEnergyCounterReadFailing = true;
        }
    }

    /// <summary>
    /// Synchronizes the managed scripts that are due: installs those that have a subject and removes the others, so a
    /// setting written without <see cref="ApplyConfigurationAsync"/> takes effect only once <see cref="UpdateScriptSubjects"/>
    /// runs at the next apply or reconnect. A script is synchronized once per connection, and a failed one is retried
    /// after <see cref="RetryInterval"/> without the others. A transport failure, also one of the authentication, ends
    /// the round for all of them. Never throws except on cancellation, so a failing synchronization does not disconnect.
    /// Sends nothing when <paramref name="authentication"/> no longer matches the host address and password.
    /// </summary>
    /// <param name="client">The HTTP client of the connection, for the reads without a password.</param>
    /// <param name="authentication">The authentication of the connection, which sends every script request and provides the firmware version.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    internal async Task SynchronizeScriptsAsync(
        HttpClient client, ShellyAuthentication authentication, CancellationToken cancellationToken)
    {
        // A host or password applied while the poll ran must not get one more round with the old one. The rounds stay
        // due for the reconnect that the change causes.
        if (!authentication.Matches(HostAddress, Password))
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

                var subject = managedScript.GetSubject(this);
                if (subject == null)
                {
                    removals.Add(managedScript);
                }
                else if (managedScript.GetUnsupportedMessage(this, authentication) is { } unsupportedMessage)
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
            managedScript.NextSynchronization = DateTimeOffset.UtcNow + RetryInterval;
        }

        // A failed removal is always debug, so a device that never had the feature on gets no new warnings, and it does
        // not count for the streak. Only the first install failure of a streak is a warning, so a persistent failure
        // does not log one per retry.
        var logLevel = isInstalling && !managedScript.IsFailing ? LogLevel.Warning : LogLevel.Debug;
        _logger.Log(logLevel, exception,
            "Shelly device {HostAddress} synchronization of the script '{ScriptName}' failed ({Message}), retrying after {RetryInterval}",
            HostAddress, managedScript.Definition.Name, message, RetryInterval);

        if (isInstalling)
            managedScript.IsFailing = true;
    }

    private async Task<(int NextOffset, int Total, int? ConfigurationRevision)> ReadVirtualNumbersPageAsync(
        HttpClient client, int offset, List<ShellyVirtualNumber> numbers, CancellationToken cancellationToken)
    {
        // The comma is escaped because the digest authentication requires it.
        using var response = await GetAuthentication().SendPollAsync(
            client,
            $"/rpc/Shelly.GetComponents?dynamic_only=true&include=%5B%22config%22%2C%22status%22%5D&offset={offset}",
            cancellationToken);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        return ShellyVirtualEnergyCounters.ReadVirtualNumbers(document.RootElement, numbers);
    }

    // Called under _updateLock.
    internal void UpdateScriptStatus(List<(int index, ShellyScriptStatus status)>? scriptData, bool isPartialUpdate)
    {
        foreach (var managedScript in _managedScripts)
        {
            var script = managedScript.GetSubject(this);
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

            if (!isFound && !isPartialUpdate)
            {
                script.MarkMissing();
                managedScript.IsSynchronized = false;
                managedScript.NextSynchronization = DateTimeOffset.UtcNow + RetryInterval;
            }
        }
    }

    /// <summary>
    /// Clears all device state, so the next connection starts like a new device.
    /// </summary>
    internal void ResetForConfigurationChange()
    {
        lock (_updateLock)
        {
            DeviceInfo = null;
            ResetState();
        }
    }

    private void ResetState()
    {
        lock (_updateLock)
        {
            StatusMapper.Reset();
            VirtualEnergyCounters.Reset();
            ResetManagedScripts();
        }
    }

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken = default)
    {
        lock (_authenticationLock)
        {
            var previous = _authentication;
            if (previous?.Matches(HostAddress, Password) == true)
            {
                // The password can have been corrected on the device.
                previous.HttpPause.RetryNow();
            }
            else
            {
                _authentication = new ShellyAuthentication(HostAddress, Password, TimeProvider);
                if (previous is not null && previous.HostAddress == HostAddress)
                    _authentication.HttpPause.ContinueFrom(previous.HttpPause);
            }
        }

        try { _configChangedSignal.Release(); }
        catch (SemaphoreFullException) { }

        return Task.CompletedTask;
    }

    // Called under _updateLock.
    private void ResetManagedScripts()
    {
        foreach (var managedScript in _managedScripts)
        {
            managedScript.IsSynchronized = false;
            managedScript.NextSynchronization = DateTimeOffset.MinValue;
            managedScript.GetSubject(this)?.Reset();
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
