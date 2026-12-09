using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Http.Json;
using System.Reactive.Disposables;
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
using Namotion.Interceptor.Registry.Abstractions;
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
    private readonly ShellyVirtualEnergyCounters _virtualEnergyCounters = new();
    private readonly ShellyRecentBluetoothDevices _recentBluetoothDevices = new();

    // Replaced as a whole under the lock and read without it, so publishing never blocks a subscribe.
    private readonly Lock _advertisementObserversLock = new();
    private IObserver<ShellyBluetoothAdvertisement>[] _advertisementObservers = [];

    // The WebSocket receive loop only; ExecuteAsync runs one at a time.
    private bool _isBluetoothDeliveryFailing;

    // Replaced as a whole, so a reader sees a list with the structure version it was built at.
    private BluButtonList? _bluButtons;

    private static readonly Version BluetoothRelayMinimumFirmwareVersion = new(1, 5, 0);

    /// <summary>The event name of the Bluetooth relay script, see <c>Scripts/bluetooth-relay.js</c>.</summary>
    internal const string BluetoothEventName = "homeblaze_bthome";

    private string? _ethernetIpAddress;
    private string? _wifiIpAddress;
    private int? _wifiSignalStrength;
    private string? _stateHostAddress;
    private ShellyAuthentication? _authentication;
    private bool _isVirtualEnergyCounterReadFailing;

    private readonly ManagedScript[] _managedScripts = CreateManagedScripts();

    // Guarded by _updateLock: set by parsing, read by the synchronization.
    private bool _hasEnergyData;
    private bool _hasBluetooth;
    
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
    public IDisposable Subscribe(IObserver<ShellyBluetoothAdvertisement> observer)
    {
        ArgumentNullException.ThrowIfNull(observer);
        lock (_advertisementObserversLock)
        {
            _advertisementObservers = [.. _advertisementObservers, observer];
        }

        return Disposable.Create(() =>
        {
            lock (_advertisementObserversLock)
            {
                var index = Array.IndexOf(_advertisementObservers, observer);
                if (index >= 0)
                    _advertisementObservers = [.. _advertisementObservers[..index], .. _advertisementObservers[(index + 1)..]];
            }
        });
    }

    /// <summary>
    /// Gets the Bluetooth devices this device relayed in the last 10 minutes, at most 32.
    /// </summary>
    internal IReadOnlyList<ShellyRecentBluetoothDevice> GetRecentBluetoothDevices() =>
        _recentBluetoothDevices.GetSnapshot(TimeProvider.GetUtcNow());

    /// <summary>
    /// Gets the <see cref="ShellyBluButton"/> subjects in the registry of this device's context, rebuilt only after a
    /// structural change of the registry, or none without a registry.
    /// </summary>
    internal ShellyBluButton[] GetBluButtons()
    {
        var registry = ((IInterceptorSubject)this).Context.TryGetService<ISubjectRegistry>();
        if (registry is null)
            return [];

        var structureVersion = registry.StructureVersion;
        var cached = Volatile.Read(ref _bluButtons);
        if (cached is not null && cached.StructureVersion == structureVersion)
            return cached.Buttons;

        var buttons = registry.KnownSubjects.Keys.OfType<ShellyBluButton>().ToArray();

        // While a structural change is in progress (an odd version), the list may miss part of it, so it is not kept.
        if ((structureVersion & 1) == 0)
            Volatile.Write(ref _bluButtons, new BluButtonList(structureVersion, buttons));

        return buttons;
    }

    /// <summary>
    /// Applies the data of a <see cref="BluetoothEventName"/> event: records the sender among the recent Bluetooth devices,
    /// publishes the broadcast and routes it to the <see cref="ShellyBluButton"/> subjects in the registry with its MAC
    /// address. Malformed data is logged at debug and dropped.
    /// </summary>
    internal void ReceiveBluetoothEvent(JsonElement data)
    {
        if (!TryReadBluetoothAdvertisement(data, out var advertisement))
        {
            if (_logger.IsEnabled(LogLevel.Debug))
                _logger.LogDebug("Shelly device {HostAddress} sent a malformed Bluetooth event: {Data}", HostAddress, data.GetRawText());

            return;
        }

        _recentBluetoothDevices.Record(advertisement);
        DeliverBluetoothAdvertisement(advertisement);
    }

    private bool TryReadBluetoothAdvertisement(JsonElement data, [NotNullWhen(true)] out ShellyBluetoothAdvertisement? advertisement)
    {
        advertisement = null;
        if (data.ValueKind != JsonValueKind.Object ||
            !data.TryGetProperty("addr", out var address) || address.ValueKind != JsonValueKind.String ||
            !data.TryGetProperty("rssi", out var rssi) || rssi.ValueKind != JsonValueKind.Number || !rssi.TryGetInt32(out var signalStrength) ||
            !data.TryGetProperty("data", out var serviceData) || serviceData.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        // Validated here so that the constructor, which normalizes, cannot throw.
        var macAddress = address.GetString()!;
        Span<byte> addressBytes = stackalloc byte[ShellyBluetoothAddress.ByteLength];
        if (!ShellyBluetoothAddress.TryParse(macAddress, addressBytes) ||
            !serviceData.TryGetBytesFromBase64(out var serviceDataBytes))
        {
            return false;
        }

        var name = data.TryGetProperty("name", out var nameElement) && nameElement.ValueKind == JsonValueKind.String
            ? nameElement.GetString()
            : null;

        advertisement = new ShellyBluetoothAdvertisement(macAddress, signalStrength, name, serviceDataBytes, this, TimeProvider.GetUtcNow());
        return true;
    }

    private void DeliverBluetoothAdvertisement(ShellyBluetoothAdvertisement advertisement)
    {
        Exception? failure = null;
        foreach (var observer in Volatile.Read(ref _advertisementObservers))
        {
            try
            {
                observer.OnNext(advertisement);
            }
            catch (Exception exception)
            {
                failure ??= exception;
            }
        }

        foreach (var button in GetBluButtons())
        {
            try
            {
                // The parsed MAC address follows a reconfigured button, which changes no structure.
                if (button.NormalizedMacAddress == advertisement.MacAddress)
                    button.ReceiveAdvertisement(advertisement);
            }
            catch (Exception exception)
            {
                failure ??= exception;
            }
        }

        ReportBluetoothDelivery(advertisement, failure);
    }

    // The WebSocket receive loop only; ExecuteAsync runs one at a time. Only the first failure of a streak is a warning, so a
    // broken receiver does not log one per broadcast.
    private void ReportBluetoothDelivery(ShellyBluetoothAdvertisement advertisement, Exception? failure)
    {
        if (failure is null)
        {
            _isBluetoothDeliveryFailing = false;
            return;
        }

        _logger.Log(_isBluetoothDeliveryFailing ? LogLevel.Debug : LogLevel.Warning, failure,
            "Shelly device {HostAddress} could not deliver a Bluetooth broadcast of {MacAddress}", HostAddress, advertisement.MacAddress);
        _isBluetoothDeliveryFailing = true;
    }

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

        ParseStatusComponents(statusJson);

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
            if (energyMeter == null || !_virtualEnergyCounters.IsReadRequired)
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
                _virtualEnergyCounters.Apply(numbers, configurationRevision, energyMeter);
            }

            _isVirtualEnergyCounterReadFailing = false;
        }
        catch (HttpRequestException exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            // Firmware without Shelly.GetComponents; reads wait for the next configuration change, so this is logged once per revision.
            _logger.LogWarning(exception, "Shelly device {HostAddress} does not support virtual components, retrying after the next configuration change", HostAddress);
            lock (_updateLock)
            {
                _virtualEnergyCounters.ApplyUnsupported(energyMeter);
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

    internal void ParseStatusComponents(JsonElement root, bool isPartialUpdate = false)
    {
        lock (_updateLock)
        {
            ParseStatusComponentsCore(root, isPartialUpdate);
        }
    }

    private void ParseStatusComponentsCore(JsonElement root, bool isPartialUpdate)
    {
        List<(int index, ShellySwitchStatus status)>? switches = null;
        List<(int index, ShellyCoverStatus status)>? covers = null;
        List<(int index, ShellyInputStatus status)>? inputs = null;
        List<(int index, ShellyTemperatureStatus status)>? temperatures = null;
        ShellyEmStatus? emStatus = null;
        ShellyEmDataStatus? emDataStatus = null;
        List<(int index, ShellyScriptStatus status)>? scripts = null;
        var isNetworkChanged = false;

        foreach (var property in root.EnumerateObject())
        {
            var (componentType, index) = ParseComponentKey(property.Name);
            switch (componentType)
            {
                case "switch":
                    var switchStatus = property.Value.Deserialize<ShellySwitchStatus>();
                    if (switchStatus != null)
                        (switches ??= []).Add((index, switchStatus));
                    break;

                case "cover":
                    var coverStatus = property.Value.Deserialize<ShellyCoverStatus>();
                    if (coverStatus != null)
                        (covers ??= []).Add((index, coverStatus));
                    break;

                case "input":
                    var inputStatus = property.Value.Deserialize<ShellyInputStatus>();
                    if (inputStatus != null)
                        (inputs ??= []).Add((index, inputStatus));
                    break;

                case "temperature":
                    var tempStatus = property.Value.Deserialize<ShellyTemperatureStatus>();
                    if (tempStatus != null)
                        (temperatures ??= []).Add((index, tempStatus));
                    break;

                case "em":
                    emStatus = property.Value.Deserialize<ShellyEmStatus>();
                    break;

                case "emdata":
                    emDataStatus = property.Value.Deserialize<ShellyEmDataStatus>();
                    if (emDataStatus != null)
                        _hasEnergyData = true;
                    break;

                case "script":
                    var scriptStatus = property.Value.Deserialize<ShellyScriptStatus>();
                    if (scriptStatus != null)
                        (scripts ??= []).Add((index, scriptStatus));
                    break;

                // Only a device with Bluetooth reports the ble component.
                case "ble":
                    _hasBluetooth = true;
                    break;

                case "sys":
                    var sysStatus = property.Value.Deserialize<ShellySysStatus>();
                    if (sysStatus != null)
                        UpdateSysStatus(sysStatus);
                    break;

                // Pushes contain only the changed fields (e.g. rssi alone), so a missing field keeps its value.
                case "eth":
                    if (property.Value.TryGetProperty("ip", out var ethernetIp))
                        _ethernetIpAddress = GetStringOrNull(ethernetIp);
                    isNetworkChanged = true;
                    break;

                case "wifi":
                    if (property.Value.TryGetProperty("sta_ip", out var wifiIp))
                        _wifiIpAddress = GetStringOrNull(wifiIp);
                    if (property.Value.TryGetProperty("rssi", out var rssi))
                        _wifiSignalStrength = rssi.ValueKind == JsonValueKind.Number ? rssi.GetInt32() : null;
                    isNetworkChanged = true;
                    break;
            }
        }

        if (isNetworkChanged)
            UpdateNetworkAdapter();

        // Only update component types that were actually present in the response.
        // WebSocket NotifyStatus messages contain only changed components —
        // calling UpdateX with an empty list would wipe existing children.
        if (switches != null)
            UpdateSwitches(switches, isPartialUpdate);
        if (covers != null)
            UpdateCovers(covers, isPartialUpdate);
        if (inputs != null)
            UpdateInputs(inputs, isPartialUpdate);
        if (temperatures != null)
            UpdateTemperatureSensors(temperatures, isPartialUpdate);
        if (emStatus != null || emDataStatus != null)
            UpdateEnergyMeter(emStatus, emDataStatus);

        // Also called without script components: a full status without the managed script means it was deleted.
        UpdateScriptStatus(scripts, isPartialUpdate);
    }

    private void UpdateNetworkAdapter()
    {
        IpAddress = _ethernetIpAddress ?? _wifiIpAddress;
        IsWireless = _ethernetIpAddress != null ? false : _wifiIpAddress != null ? true : null;
        SignalStrength = IsWireless == true ? _wifiSignalStrength : null;
    }

    private static string? GetStringOrNull(JsonElement element) =>
        element.ValueKind == JsonValueKind.String ? element.GetString() : null;

    internal static (string componentType, int index) ParseComponentKey(string key)
    {
        var colonIndex = key.IndexOf(':');
        if (colonIndex < 0)
            return (key, 0);

        var componentType = key[..colonIndex];
        if (int.TryParse(key[(colonIndex + 1)..], out var index))
            return (componentType, index);

        return (key, 0);
    }

    private void UpdateSwitches(List<(int index, ShellySwitchStatus status)> switchData, bool isPartialUpdate)
    {
        if (switchData.Count == 0 && Switches.Length == 0)
            return;

        if (!isPartialUpdate)
        {
            var ordered = switchData.OrderBy(s => s.index).ToList();

            if (Switches.Length != ordered.Count)
            {
                foreach (var oldSwitch in Switches)
                    oldSwitch.Dispose();
                Switches = ordered.Select(s => new ShellySwitch(this, s.index)).ToArray();
            }

            for (var i = 0; i < ordered.Count; i++)
            {
                var status = ordered[i].status;
                var previousIsOn = Switches[i].IsOn;

                Switches[i].IsOn = status.IsOutputOn;
                Switches[i].Source = status.Source;
                Switches[i].MeasuredPower = status.ActivePower;
                Switches[i].TotalImportedEnergy = status.ActiveEnergy?.Total;
                Switches[i].TotalExportedEnergy = status.ReturnedActiveEnergy?.Total;
                Switches[i].ElectricalVoltage = status.Voltage;
                Switches[i].ElectricalCurrent = status.Current;
                Switches[i].Temperature = status.Temperature?.TemperatureCelsius;
                Switches[i].LastUpdated = DateTimeOffset.UtcNow;

                if (previousIsOn != status.IsOutputOn && status.IsOutputOn != null)
                    Switches[i].PublishSwitchEvent();
            }
        }
        else
        {
            foreach (var (componentIndex, status) in switchData)
            {
                var sw = Switches.FirstOrDefault(s => s.Index == componentIndex);
                if (sw == null) continue;

                var previousIsOn = sw.IsOn;
                if (status.IsOutputOn != null) sw.IsOn = status.IsOutputOn;
                if (status.Source != null) sw.Source = status.Source;
                if (status.ActivePower != null) sw.MeasuredPower = status.ActivePower;
                if (status.ActiveEnergy != null) sw.TotalImportedEnergy = status.ActiveEnergy.Total;
                if (status.ReturnedActiveEnergy != null) sw.TotalExportedEnergy = status.ReturnedActiveEnergy.Total;
                if (status.Voltage != null) sw.ElectricalVoltage = status.Voltage;
                if (status.Current != null) sw.ElectricalCurrent = status.Current;
                if (status.Temperature != null) sw.Temperature = status.Temperature.TemperatureCelsius;
                sw.LastUpdated = DateTimeOffset.UtcNow;

                if (previousIsOn != sw.IsOn && sw.IsOn != null)
                    sw.PublishSwitchEvent();
            }
        }
    }

    private void UpdateCovers(List<(int index, ShellyCoverStatus status)> coverData, bool isPartialUpdate)
    {
        if (coverData.Count == 0 && Covers.Length == 0)
            return;

        if (!isPartialUpdate)
        {
            var ordered = coverData.OrderBy(c => c.index).ToList();

            if (Covers.Length != ordered.Count)
            {
                Covers = ordered.Select(c => new ShellyCover(this, c.index)).ToArray();
            }

            for (var i = 0; i < ordered.Count; i++)
            {
                var status = ordered[i].status;
                Covers[i].MeasuredPower = status.ActivePower;
                Covers[i].TotalImportedEnergy = status.ActiveEnergy?.Total;
                Covers[i].ElectricalVoltage = status.Voltage;
                Covers[i].ElectricalCurrent = status.Current;
                Covers[i].ElectricalFrequency = status.Frequency;
                Covers[i].PowerFactor = status.PowerFactor;
                Covers[i].Temperature = status.Temperature?.TemperatureCelsius;
                Covers[i].Source = status.Source;
                Covers[i].LastDirection = status.LastDirection;
                Covers[i].CurrentPosition = status.CurrentPosition;
                Covers[i].ApiState = status.State;
                Covers[i].IsCalibrating = status.HasPositionControl == false;
                Covers[i].LastUpdated = DateTimeOffset.UtcNow;
            }
        }
        else
        {
            foreach (var (componentIndex, status) in coverData)
            {
                var cover = Covers.FirstOrDefault(c => c.Index == componentIndex);
                if (cover == null) continue;

                if (status.ActivePower != null) cover.MeasuredPower = status.ActivePower;
                if (status.ActiveEnergy != null) cover.TotalImportedEnergy = status.ActiveEnergy.Total;
                if (status.Voltage != null) cover.ElectricalVoltage = status.Voltage;
                if (status.Current != null) cover.ElectricalCurrent = status.Current;
                if (status.Frequency != null) cover.ElectricalFrequency = status.Frequency;
                if (status.PowerFactor != null) cover.PowerFactor = status.PowerFactor;
                if (status.Temperature != null) cover.Temperature = status.Temperature.TemperatureCelsius;
                if (status.Source != null) cover.Source = status.Source;
                if (status.LastDirection != null) cover.LastDirection = status.LastDirection;
                if (status.CurrentPosition != null) cover.CurrentPosition = status.CurrentPosition;
                if (status.State != null) cover.ApiState = status.State;
                if (status.HasPositionControl != null) cover.IsCalibrating = status.HasPositionControl == false;
                cover.LastUpdated = DateTimeOffset.UtcNow;
            }
        }
    }

    private void UpdateInputs(List<(int index, ShellyInputStatus status)> inputData, bool isPartialUpdate)
    {
        if (inputData.Count == 0 && Inputs.Length == 0)
            return;

        if (!isPartialUpdate)
        {
            var ordered = inputData.OrderBy(i => i.index).ToList();

            if (Inputs.Length != ordered.Count)
            {
                Inputs = ordered.Select(i => new ShellyInput(i.index)).ToArray();
            }

            for (var i = 0; i < ordered.Count; i++)
            {
                var status = ordered[i].status;
                Inputs[i].IsActive = status.IsActive;
                Inputs[i].TotalCount = status.Counts?.Total;
                Inputs[i].CountFrequency = status.Frequency;
                Inputs[i].LastUpdated = DateTimeOffset.UtcNow;
            }
        }
        else
        {
            foreach (var (componentIndex, status) in inputData)
            {
                var input = Inputs.FirstOrDefault(inp => inp.Index == componentIndex);
                if (input == null) continue;

                if (status.IsActive != null) input.IsActive = status.IsActive;
                if (status.Counts != null) input.TotalCount = status.Counts.Total;
                if (status.Frequency != null) input.CountFrequency = status.Frequency;
                input.LastUpdated = DateTimeOffset.UtcNow;
            }
        }
    }

    private void UpdateTemperatureSensors(List<(int index, ShellyTemperatureStatus status)> tempData, bool isPartialUpdate)
    {
        if (tempData.Count == 0 && TemperatureSensors.Length == 0)
            return;

        if (!isPartialUpdate)
        {
            var ordered = tempData.OrderBy(t => t.index).ToList();

            if (TemperatureSensors.Length != ordered.Count)
            {
                TemperatureSensors = ordered.Select(t => new ShellyTemperatureSensor(t.index)).ToArray();
            }

            for (var i = 0; i < ordered.Count; i++)
            {
                TemperatureSensors[i].Temperature = ordered[i].status.TemperatureCelsius;
                TemperatureSensors[i].LastUpdated = DateTimeOffset.UtcNow;
            }
        }
        else
        {
            foreach (var (componentIndex, status) in tempData)
            {
                var sensor = TemperatureSensors.FirstOrDefault(s => s.Index == componentIndex);
                if (sensor == null) continue;

                if (status.TemperatureCelsius != null) sensor.Temperature = status.TemperatureCelsius;
                sensor.LastUpdated = DateTimeOffset.UtcNow;
            }
        }
    }

    private void UpdateEnergyMeter(ShellyEmStatus? emStatus, ShellyEmDataStatus? emDataStatus)
    {
        // Only em:0 creates the meter; the device pushes emdata:0 on its own once per minute.
        if (emStatus != null)
        {
            EnergyMeter ??= new ShellyEnergyMeter();
            EnergyMeter.UpdateFromStatus(emStatus);
        }

        if (emDataStatus != null)
            EnergyMeter?.UpdateFromDataStatus(emDataStatus);
    }

    private void UpdateScriptStatus(List<(int index, ShellyScriptStatus status)>? scriptData, bool isPartialUpdate)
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

    private void UpdateSysStatus(ShellySysStatus sysStatus)
    {
        if (sysStatus.Uptime != null)
            Uptime = TimeSpan.FromSeconds(sysStatus.Uptime.Value);

        if (sysStatus.ConfigurationRevision is { } configurationRevision)
            _virtualEnergyCounters.ObserveConfigurationRevision(configurationRevision);

        // Partial updates omit available_updates; a full status always contains it, possibly empty.
        if (sysStatus.AvailableUpdates != null)
            AvailableSoftwareUpdate = sysStatus.AvailableUpdates.Stable?.Version;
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
            foreach (var sw in Switches)
                sw.Dispose();

            Switches = [];
            Covers = [];
            Inputs = [];
            TemperatureSensors = [];
            EnergyMeter = null;
            Uptime = null;
            _virtualEnergyCounters.Reset();
            _hasEnergyData = false;
            _hasBluetooth = false;
            ResetManagedScripts();

            _ethernetIpAddress = null;
            _wifiIpAddress = null;
            _wifiSignalStrength = null;
            UpdateNetworkAdapter();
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
            static (device, _) => device._hasEnergyData
                ? null
                : "Requires a Pro 3EM in the triphase profile (the device has no emdata:0 component)"),
        new ManagedScript(
            ShellyScriptDefinition.BluetoothRelay,
            "Bluetooth relay script",
            static device => device.IsBluetoothRelayEnabled,
            static device => device.BluetoothRelayScript,
            static (device, script) => device.BluetoothRelayScript = script,
            static (device, authentication) => GetBluetoothRelayUnsupportedMessage(device._hasBluetooth, authentication.FirmwareVersion))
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

    private sealed record BluButtonList(long StructureVersion, ShellyBluButton[] Buttons);
}
