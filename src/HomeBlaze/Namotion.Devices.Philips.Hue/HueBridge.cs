using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.Abstractions.Devices;
using HomeBlaze.Abstractions.Networking;
using HomeBlaze.Abstractions.Sensors;
using HueApi;
using HueApi.BridgeLocator;
using HueApi.Models;
using HueApi.Models.Responses;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Attributes;

namespace Namotion.Devices.Philips.Hue;

/// <summary>
/// Philips Hue Bridge for controlling lights, sensors, and buttons.
/// Discovers and manages child devices via the Hue API.
/// </summary>
[Category("Lighting")]
[Description("Philips Hue Bridge for controlling lights, sensors, and buttons")]
[DisplayName("Philips Hue bridge")]
[SubjectIcon("Hub")]
[InterceptorSubject]
public partial class HueBridge : BackgroundService,
    IConfigurable,
    IMonitoredService,
    IHubDevice,
    IConnectionState,
    IPowerSensor,
    ITitleProvider,
    IIconProvider,
    ILastUpdatedProvider
{
    /// <summary>
    /// Delay in milliseconds after setting brightness on an off light.
    /// The Hue bridge requires turning a light on before changing brightness.
    /// This delay gives the bridge time to process the change before turning the light off again,
    /// so the brightness is remembered for the next time the light is turned on.
    /// </summary>
    internal const int SetBrightnessWhileOffDelayMs = 3000;

    private const int MaxConsecutivePollFailures = 3;

    /// <summary>
    /// The default <see cref="PollingInterval"/>, in seconds.
    /// </summary>
    public const int DefaultPollingIntervalSeconds = 60;

    /// <summary>
    /// The default <see cref="RetryInterval"/>, in seconds.
    /// </summary>
    public const int DefaultRetryIntervalSeconds = 30;

    /// <summary>
    /// The shortest <see cref="PollingInterval"/> and <see cref="RetryInterval"/>, in seconds; a shorter one is raised to it.
    /// </summary>
    public const int MinimumIntervalSeconds = 5;

    /// <summary>
    /// The longest <see cref="PollingInterval"/> and <see cref="RetryInterval"/>, in seconds; a longer one is lowered to it.
    /// </summary>
    public const int MaximumIntervalSeconds = 3600;

    private const string InvalidHostAddressMessage =
        "Enter an IP address or host name, optionally with a port, without https://. An IPv6 address needs brackets.";

    private static readonly TimeSpan HostAddressTimeout = TimeSpan.FromSeconds(5);

    private readonly ILogger<HueBridge> _logger;
    private readonly Func<HttpMessageHandler> _createIdentityHandler;
    private readonly Func<IReadOnlyList<IBridgeLocator>> _createLocators;
    private readonly TimeProvider _timeProvider;
    private readonly SemaphoreSlim _configChangedSignal = new(0, 1);
    private readonly Lock _clientLock = new();

    // Set under _clientLock once the bridge is disposed, so no operation can build a client that
    // nothing is left to release.
    private bool _disposed;

    private HttpClient? _httpClient;
    private LocalHueApi? _client;

    // Used only by the polling loop, one poll at a time.
    private readonly HueResourceReaders _resourceReaders;

    internal HueDevice[] Devices { get; set; }

    [Configuration]
    public partial string? BridgeId { get; set; }

    /// <summary>
    /// The IP address or host name of the bridge, optionally with a port (443 by default), or null to always search
    /// for the bridge. An IPv6 address is enclosed in brackets. Each connection attempt tries it before the search
    /// and uses it only when the device there reports the <see cref="BridgeId"/>.
    /// </summary>
    [Configuration]
    public partial string? HostAddress { get; set; }

    [Configuration(IsSecret = true)]
    public partial string? AppKey { get; set; }

    [Configuration]
    public partial TimeSpan PollingInterval { get; set; }

    [Configuration]
    public partial TimeSpan RetryInterval { get; set; }

    [State]
    public partial bool IsConnected { get; internal set; }

    /// <summary>
    /// Gets a value indicating whether the bridge accepted the request for the event stream that delivers live updates.
    /// Without it, values only change with the next poll.
    /// </summary>
    [State(IsDiscrete = true)]
    public partial bool IsEventStreamConnected { get; internal set; }

    /// <summary>
    /// Gets why the event stream is not connected while the bridge is, or <c>null</c>.
    /// </summary>
    [State]
    public partial string? EventStreamStatusMessage { get; internal set; }

    [State]
    public partial Dictionary<string, HueGroup> Rooms { get; internal set; }

    [State]
    public partial Dictionary<string, HueGroup> Zones { get; internal set; }

    [State]
    public partial Dictionary<string, HueLightbulb> Lights { get; internal set; }

    [State]
    public partial Dictionary<string, HueButtonDevice> ButtonDevices { get; internal set; }

    [State]
    public partial Dictionary<string, HueMotionDevice> MotionSensors { get; internal set; }

    [State]
    public partial Dictionary<string, HueDevice> OtherDevices { get; internal set; }

    [State]
    public partial DateTimeOffset? LastUpdated { get; internal set; }

    [State]
    public partial ServiceStatus Status { get; internal set; }

    // Tracked, so that the derived properties that read it change when it is fetched or reset.
    internal partial LocatedBridge? Bridge { get; set; }

    [State]
    public partial string? StatusMessage { get; internal set; }

    [Derived]
    public string? Title => "Hue Bridge (" + (Bridge?.IpAddress ?? "?") + ")";

    [Derived]
    public string IconName => IsConnected ? "Hub" : "HubOutlined";

    [Derived]
    public string? IconColor => IsConnected ? "Success" : null;

    [Derived]
    public decimal? Power => IsConnected ? 3.0m : null;

    [Derived]
    public decimal? TotalConsumedEnergy => null;

    [Derived]
    [State(Unit = StateUnit.Watt)]
    public decimal? CombinedPower =>
        IsConnected ? Power + Lights.Values.Sum(light => light.Power ?? 0m) : null;

    public HueBridge(ILogger<HueBridge> logger)
        : this(
            logger,
            HueBridgeIdentity.CreateHandler,
            () =>
            [
                new HttpBridgeLocator(),
                new MdnsBridgeLocator(),
                new SsdpBridgeLocator(),
                new LocalNetworkScanBridgeLocator()
            ],
            TimeProvider.System)
    {
    }

    internal HueBridge(
        ILogger<HueBridge> logger,
        Func<HttpMessageHandler> createIdentityHandler,
        Func<IReadOnlyList<IBridgeLocator>> createLocators,
        TimeProvider timeProvider)
    {
        _logger = logger;
        _createIdentityHandler = createIdentityHandler;
        _createLocators = createLocators;
        _timeProvider = timeProvider;
        _resourceReaders = new HueResourceReaders(timeProvider);

        // The event stream carries state changes; this poll only reconciles the device set, so it is
        // deliberately slow.
        PollingInterval = TimeSpan.FromSeconds(DefaultPollingIntervalSeconds);
        RetryInterval = TimeSpan.FromSeconds(DefaultRetryIntervalSeconds);

        Lights = new();
        MotionSensors = new();
        ButtonDevices = new();
        Rooms = new();
        Zones = new();
        Devices = [];
        OtherDevices = new();
    }

    /// <summary>
    /// Gets or creates the cached authenticated Hue API client.
    /// </summary>
    internal LocalHueApi GetOrCreateClient()
    {
        lock (_clientLock)
        {
            // Disposal is reported as such rather than as a disconnection, even though Dispose clears
            // IsConnected on its way past: "the bridge is gone" and "the bridge is not up yet" are
            // different answers to a caller deciding whether to retry.
            ObjectDisposedException.ThrowIf(_disposed, this);

            // An operation may only use a connection the loop is maintaining. Building its own would
            // reach the bridge and physically succeed, but nothing would be streaming or polling it,
            // so every derived value stayed at its pre-command reading for as long as the loop was
            // failing to connect. Refusing is honest, and the caller surfaces it.
            if (!IsConnected)
            {
                throw new InvalidOperationException(
                    "Bridge is not connected. " + (StatusMessage ?? "Waiting for the connection to be established."));
            }

            return ConnectClient(out _);
        }
    }

    /// <summary>
    /// The connection loop's own entry point. It is what establishes the connection, so unlike an
    /// operation it is not subject to the connected check.
    /// </summary>
    private LocalHueApi ConnectClient(out HttpClient connectedHttpClient)
    {
        lock (_clientLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_client is not null)
            {
                connectedHttpClient = _httpClient!;
                return _client;
            }

            if (AppKey == null || Bridge == null)
            {
                throw new InvalidOperationException("Bridge is not configured or not discovered.");
            }

            // The SDK passes no timeout, leaving HttpClient's 100s default. A poll is 11 sequential
            // requests, so an unresponsive bridge would otherwise stall one for nearly twenty minutes.
            var httpClient = new HttpClient(new HttpClientHandler
            {
                ServerCertificateCustomValidationCallback =
                    HttpClientHandler.DangerousAcceptAnyServerCertificateValidator
            })
            {
                Timeout = TimeSpan.FromSeconds(10)
            };

            try
            {
                // Configures the base address and the application key header of the HttpClient.
                var client = new LocalHueApi(Bridge.IpAddress, AppKey, httpClient);
                _httpClient = httpClient;
                _client = client;
                connectedHttpClient = httpClient;
                return client;
            }
            catch
            {
                httpClient.Dispose();
                throw;
            }
        }
    }

    /// <summary>
    /// Releases a failed or shutting-down client. A subsequent connection attempt creates
    /// a fresh HttpClient because HueApi configures it during construction and .NET forbids changing
    /// those properties after the first request.
    /// </summary>
    internal void ResetClient(LocalHueApi client)
    {
        HttpClient? httpClient;
        lock (_clientLock)
        {
            if (!ReferenceEquals(_client, client))
            {
                return;
            }

            _client = null;
            httpClient = _httpClient;
            _httpClient = null;
        }

        httpClient?.Dispose();
    }

    /// <inheritdoc />
    public Task ApplyConfigurationAsync(CancellationToken cancellationToken)
    {
        if (_configChangedSignal.CurrentCount == 0)
        {
            _configChangedSignal.Release();
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            LocalHueApi? client = null;

            try
            {
                Status = ServiceStatus.Starting;
                StatusMessage = null;

                if (string.IsNullOrEmpty(BridgeId) || string.IsNullOrEmpty(AppKey))
                {
                    Status = ServiceStatus.Error;
                    StatusMessage = "Bridge not configured. Set BridgeId and AppKey.";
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

                // Discovery
                var bridge = await DiscoverBridgeAsync(stoppingToken);
                if (bridge == null)
                {
                    StatusMessage = "Bridge not found on network";
                    try
                    {
                        await Task.Delay(EffectiveRetryInterval, _timeProvider, stoppingToken);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }

                    continue;
                }

                Bridge = bridge;

                client = ConnectClient(out var httpClient);

                using var pollSignal = new SemaphoreSlim(0, 1);
                using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);

                Status = ServiceStatus.Running;
                IsConnected = true;
                StatusMessage = null;

                var eventStream = new HueEventStream(
                    this, httpClient.BaseAddress!, AppKey!, pollSignal, _timeProvider, _logger);

                // The polling loop reconciles before its first delay, so the first poll is covered by
                // the same tolerance as every later one. Its failure counter is per connection, so
                // leaving the first poll outside meant a bridge that rejected every poll reconnected
                // forever without the tolerance ever running.
                var eventStreamTask = eventStream.RunAsync(linkedCts.Token);
                var pollingTask = RunPollingLoopAsync(httpClient, pollSignal, linkedCts.Token);

                // The event stream reconnects by itself, so normally only the polling loop ends. An unexpected
                // fault of the event stream must not sit unobserved behind the polling loop, so it ends the
                // connection as well.
                await Task.WhenAny(eventStreamTask, pollingTask);
                await linkedCts.CancelAsync();
                try
                {
                    await Task.WhenAll(eventStreamTask, pollingTask);
                }
                finally
                {
                    IsEventStreamConnected = false;
                    EventStreamStatusMessage = null;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(exception, "Hue Bridge connection failed.");
                IsConnected = false;
                Status = ServiceStatus.Error;
                StatusMessage = exception.Message;

                try
                {
                    await Task.Delay(EffectiveRetryInterval, _timeProvider, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
            finally
            {
                IsConnected = false;

                if (client is not null)
                {
                    ResetClient(client);
                }
            }
        }

        Status = ServiceStatus.Stopped;
        StatusMessage = null;
    }

    /// <summary>
    /// Finds the configured bridge, first at the <see cref="HostAddress"/>, keeping a failure local to the
    /// locator that caused it: the SDK's aggregate helpers let one locator's exception abandon the whole discovery.
    /// </summary>
    internal async Task<LocatedBridge?> DiscoverBridgeAsync(CancellationToken cancellationToken)
    {
        if (await LocateAtHostAddressAsync(cancellationToken) is { } bridgeAtHostAddress)
        {
            return bridgeAtHostAddress;
        }

        foreach (var locator in _createLocators())
        {
            cancellationToken.ThrowIfCancellationRequested();

            // The network scan probes the whole subnet, so it gets the longer budget and goes last.
            var timeout = locator is LocalNetworkScanBridgeLocator
                ? TimeSpan.FromSeconds(30)
                : TimeSpan.FromSeconds(5);

            using var locatorCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            locatorCancellation.CancelAfter(timeout);

            LocatedBridge? bridge;
            try
            {
                // Enumerated inside the try: the interface returns IEnumerable, so a lazy locator
                // would otherwise throw past the catch that exists to contain it.
                var bridges = await locator.LocateBridgesAsync(locatorCancellation.Token);
                // Locators and the mDNS announcement differ in the case of the ID.
                bridge = bridges.FirstOrDefault(locatedBridge =>
                    string.Equals(locatedBridge.BridgeId, BridgeId, StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                _logger.LogWarning(exception, "Hue locator {Locator} failed.", locator.GetType().Name);
                continue;
            }

            if (bridge is not null)
            {
                return bridge;
            }
        }

        return null;
    }

    /// <summary>
    /// Gets the bridge at the <see cref="HostAddress"/>, or null when none is configured or the device there
    /// does not report the configured <see cref="BridgeId"/>.
    /// </summary>
    private async Task<LocatedBridge?> LocateAtHostAddressAsync(CancellationToken cancellationToken)
    {
        var hostAddress = HostAddress?.Trim();
        if (string.IsNullOrEmpty(hostAddress))
        {
            return null;
        }

        if (HueBridgeIdentity.TryCreateBaseAddress(hostAddress) is not { } baseAddress)
        {
            _logger.LogWarning(
                "The Hue host address {HostAddress} is invalid, searching for the bridge. {Reason}",
                hostAddress, InvalidHostAddressMessage);
            return null;
        }

        using var timeoutCancellation = new CancellationTokenSource(HostAddressTimeout, _timeProvider);
        using var requestCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken, timeoutCancellation.Token);

        string reportedBridgeId;
        try
        {
            reportedBridgeId = await HueBridgeIdentity.ReadBridgeIdAsync(
                _createIdentityHandler(), baseAddress, requestCancellation.Token);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(
                exception, "No Hue bridge answered at the host address {HostAddress}, searching for the bridge.", hostAddress);
            return null;
        }

        var bridgeId = BridgeId;
        if (!string.Equals(reportedBridgeId, bridgeId, StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogWarning(
                "The Hue bridge at the host address {HostAddress} is {ReportedBridgeId} and not {BridgeId}, searching for the bridge.",
                hostAddress, reportedBridgeId, bridgeId);
            return null;
        }

        return new LocatedBridge(reportedBridgeId, hostAddress, null);
    }

    /// <summary>
    /// Gets why <paramref name="hostAddress"/> is no valid <see cref="HostAddress"/>, or null when it is valid or blank.
    /// </summary>
    public static string? ValidateHostAddress(string? hostAddress) =>
        string.IsNullOrWhiteSpace(hostAddress) || HueBridgeIdentity.TryCreateBaseAddress(hostAddress.Trim()) is not null
            ? null
            : InvalidHostAddressMessage;

    private TimeSpan EffectivePollingInterval => GetEffectiveInterval(PollingInterval, DefaultPollingIntervalSeconds);

    internal TimeSpan EffectiveRetryInterval => GetEffectiveInterval(RetryInterval, DefaultRetryIntervalSeconds);

    /// <summary>
    /// Gets the interval a bridge runs with for a configured interval: the configured interval clamped to
    /// <see cref="MinimumIntervalSeconds"/> through <see cref="MaximumIntervalSeconds"/>, or the default when it is
    /// zero or negative.
    /// </summary>
    /// <param name="configured">The configured interval, such as <see cref="PollingInterval"/>.</param>
    /// <param name="defaultSeconds">The interval in seconds to use when the configured one is zero or negative.</param>
    /// <returns>The effective interval.</returns>
    public static TimeSpan GetEffectiveInterval(TimeSpan configured, int defaultSeconds)
    {
        if (configured <= TimeSpan.Zero)
        {
            return TimeSpan.FromSeconds(defaultSeconds);
        }

        var minimum = TimeSpan.FromSeconds(MinimumIntervalSeconds);
        var maximum = TimeSpan.FromSeconds(MaximumIntervalSeconds);
        return configured < minimum ? minimum : configured > maximum ? maximum : configured;
    }

    private async Task RunPollingLoopAsync(
        HttpClient httpClient, SemaphoreSlim pollSignal, CancellationToken cancellationToken)
    {
        var consecutiveFailures = 0;

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await PollDevicesAsync(httpClient, cancellationToken);
                consecutiveFailures = 0;
                StatusMessage = null;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                consecutiveFailures++;
                if (consecutiveFailures >= MaxConsecutivePollFailures)
                {
                    throw;
                }

                // Status stays Running because the connection is kept, so the message is the only signal
                // that the device set is not being reconciled. Without it a bridge whose first poll
                // failed would look healthy while exposing nothing at all.
                // LastUpdated rather than an empty device set, which is also what a bridge that owns
                // nothing reports. The cause is appended because this message is the only one a caller
                // sees while the failure is tolerated, and GetOrCreateClient splices it into its refusal.
                StatusMessage =
                    (LastUpdated is null
                        ? $"No device list yet, reconciliation poll failed ({consecutiveFailures} of {MaxConsecutivePollFailures}): "
                        : $"Device list may be stale, reconciliation poll failed ({consecutiveFailures} of {MaxConsecutivePollFailures}): ")
                    + exception.Message;

                // A teardown takes the event stream with it, and that stream carries the state
                // changes; this poll only reconciles the device set.
                _logger.LogWarning(
                    exception,
                    "Hue poll failed ({FailureCount} in a row, connection dropped after {MaxFailureCount}). " +
                    "Keeping the connection and reconciling at the next interval.",
                    consecutiveFailures, MaxConsecutivePollFailures);
            }

            // A bridge that is gone or got another address is noticed by failing polls, so they follow sooner.
            var interval = consecutiveFailures > 0 && EffectiveRetryInterval < EffectivePollingInterval
                ? EffectiveRetryInterval
                : EffectivePollingInterval;

            await WaitForNextPollAsync(pollSignal, interval, cancellationToken);
        }
    }

    /// <summary>
    /// Waits for the interval or until the event stream requests a poll.
    /// </summary>
    private async Task WaitForNextPollAsync(SemaphoreSlim pollSignal, TimeSpan interval, CancellationToken cancellationToken)
    {
        using var intervalCancellation = new CancellationTokenSource(interval, _timeProvider);
        using var waitCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken, intervalCancellation.Token);

        try
        {
            await pollSignal.WaitAsync(waitCancellation.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // The interval elapsed.
        }
    }

    internal async Task PollDevicesAsync(HttpClient httpClient, CancellationToken cancellationToken)
    {
        // Issued one at a time: 11 at once trips the bridge's rate limiter, which answers 429 with an
        // HTML error page.
        var zigbeeConnectivities = await _resourceReaders.ZigbeeConnectivity.ReadAsync(httpClient, cancellationToken);
        var devicePowers = await _resourceReaders.DevicePower.ReadAsync(httpClient, cancellationToken);
        var devices = await _resourceReaders.Device.ReadAsync(httpClient, cancellationToken);
        var rooms = await _resourceReaders.Room.ReadAsync(httpClient, cancellationToken);
        var zones = await _resourceReaders.Zone.ReadAsync(httpClient, cancellationToken);
        var lights = await _resourceReaders.Light.ReadAsync(httpClient, cancellationToken);
        var buttons = await _resourceReaders.Button.ReadAsync(httpClient, cancellationToken);
        var motions = await _resourceReaders.Motion.ReadAsync(httpClient, cancellationToken);
        var groupedLights = await _resourceReaders.GroupedLight.ReadAsync(httpClient, cancellationToken);
        var temperatures = await _resourceReaders.Temperature.ReadAsync(httpClient, cancellationToken);
        var lightLevels = await _resourceReaders.LightLevel.ReadAsync(httpClient, cancellationToken);

        var existingDevices = Devices;
        var allDevices = devices
            .Select(device =>
            {
                var services = device.Services?.Select(service => service.Rid).ToArray() ?? [];
                var zigbeeConnectivity = zigbeeConnectivities.SingleOrDefault(item => services.Contains(item.Id));
                var devicePower = devicePowers.SingleOrDefault(item => services.Contains(item.Id));

                // Try to find existing device by ResourceId
                var existingDevice = existingDevices.SingleOrDefault(existing => existing.ResourceId == device.Id);

                // Light device
                var lightService = device.Services?.SingleOrDefault(service => service.Rtype == "light");
                if (lightService is not null)
                {
                    var light = lights.SingleOrDefault(item => item.Id == lightService.Rid);
                    if (light is not null)
                    {
                        if (existingDevice is HueLightbulb existingLightbulb)
                        {
                            return existingLightbulb.Update(device, zigbeeConnectivity, light);
                        }

                        return new HueLightbulb(device, zigbeeConnectivity, light, this);
                    }
                }

                // Motion sensor device
                var motionService = device.Services?.SingleOrDefault(service => service.Rtype == "motion");
                if (motionService is not null)
                {
                    var motion = motions.SingleOrDefault(item => item.Id == motionService.Rid);
                    if (motion is not null)
                    {
                        var temperature = temperatures.SingleOrDefault(item => services.Contains(item.Id));
                        var lightLevel = lightLevels.SingleOrDefault(item => services.Contains(item.Id));

                        if (existingDevice is HueMotionDevice existingMotion)
                        {
                            return existingMotion.Update(device, zigbeeConnectivity, devicePower, temperature, lightLevel, motion);
                        }

                        return new HueMotionDevice(device, zigbeeConnectivity, devicePower, temperature, lightLevel, motion, this);
                    }
                }

                // Button device
                var buttonServices = device.Services?
                    .Where(service => service.Rtype == "button")
                    .Select(service => buttons.SingleOrDefault(button => button.Id == service.Rid))
                    .Where(button => button is not null)
                    .ToArray();

                if (buttonServices is not null && buttonServices.Length > 0)
                {
                    if (existingDevice is HueButtonDevice existingButtonDevice)
                    {
                        return existingButtonDevice.Update(device, zigbeeConnectivity, devicePower, buttonServices!);
                    }

                    return new HueButtonDevice(device, zigbeeConnectivity, devicePower, buttonServices!, this);
                }

                // Generic device
                if (existingDevice is not null)
                {
                    return existingDevice.Update(device, zigbeeConnectivity);
                }

                return new HueDevice(device, zigbeeConnectivity, this);
            })
            .OrderBy(device => device.Title)
            .ToArray();

        Devices = allDevices;

        var newLights = allDevices.OfType<HueLightbulb>().ToDictionary(d => d.ResourceId.ToString());
        if (!DictionaryEquals(Lights, newLights))
            Lights = newLights;

        var newMotionSensors = allDevices.OfType<HueMotionDevice>().ToDictionary(d => d.ResourceId.ToString());
        if (!DictionaryEquals(MotionSensors, newMotionSensors))
            MotionSensors = newMotionSensors;

        var newButtonDevices = allDevices.OfType<HueButtonDevice>().ToDictionary(d => d.ResourceId.ToString());
        if (!DictionaryEquals(ButtonDevices, newButtonDevices))
            ButtonDevices = newButtonDevices;

        var newOtherDevices = allDevices
            .Except(newLights.Values)
            .Except(newMotionSensors.Values)
            .Except(newButtonDevices.Values)
            .ToDictionary(d => d.ResourceId.ToString());

        if (!DictionaryEquals(OtherDevices, newOtherDevices))
            OtherDevices = newOtherDevices;

        // Rooms
        var existingRooms = Rooms.Values;
        var newRooms = rooms
            .Select(room =>
            {
                var roomServices = room.Services?.Select(service => service.Rid).ToArray() ?? [];
                var groupedLight = groupedLights.SingleOrDefault(grouped => roomServices.Contains(grouped.Id));
                var roomLights = allDevices
                    .OfType<HueLightbulb>()
                    .Where(light => IsGroupChild(light, room.Children))
                    .ToArray();

                var existingRoom = existingRooms.SingleOrDefault(existing => existing.ResourceId == room.Id);
                if (existingRoom is not null)
                {
                    return existingRoom.Update(room, groupedLight, roomLights);
                }

                return new HueGroup(room, groupedLight, roomLights, this);
            })
            .ToDictionary(room => room.ResourceId.ToString());

        if (!DictionaryEquals(Rooms, newRooms))
            Rooms = newRooms;

        // Zones
        var existingZones = Zones.Values;
        var newZones = zones
            .Select(zone =>
            {
                var zoneServices = zone.Services?.Select(service => service.Rid).ToArray() ?? [];
                var groupedLight = groupedLights.SingleOrDefault(grouped => zoneServices.Contains(grouped.Id));
                var zoneLights = allDevices
                    .OfType<HueLightbulb>()
                    .Where(light => IsGroupChild(light, zone.Children))
                    .ToArray();

                var existingZone = existingZones.SingleOrDefault(existing => existing.ResourceId == zone.Id);
                if (existingZone is not null)
                {
                    return existingZone.Update(zone, groupedLight, zoneLights);
                }

                return new HueGroup(zone, groupedLight, zoneLights, this);
            })
            .ToDictionary(zone => zone.ResourceId.ToString());

        if (!DictionaryEquals(Zones, newZones))
            Zones = newZones;

        LastUpdated = DateTimeOffset.Now;
    }

    /// <summary>
    /// Gets whether a room or zone holds the light, either as a device or as a light service.
    /// </summary>
    internal static bool IsGroupChild(HueLightbulb light, List<ResourceIdentifier> children)
    {
        foreach (var child in children)
        {
            if (child.Rid == light.ResourceId || child.Rid == light.ReferenceId)
            {
                return true;
            }
        }

        return false;
    }

    internal void ApplyEvents(List<EventStreamResponse> events)
    {
        foreach (var eventResponse in events)
        {
            foreach (var data in eventResponse.Data)
            {
                if (data.Type == "button")
                {
                    var buttonDevice = Devices
                        .OfType<HueButtonDevice>()
                        .SingleOrDefault(device => device.ResourceId == data.Owner?.Rid);

                    var button = buttonDevice?.Buttons.SingleOrDefault(existingButton => existingButton.ResourceId == data.Id);
                    if (button is not null)
                    {
                        button.ApplyEventStreamUpdate(current => Merge(current, data));
                    }
                }
                else if (data.Type == "light")
                {
                    var lightDevice = Devices
                        .OfType<HueLightbulb>()
                        .SingleOrDefault(device => device.ResourceId == data.Owner?.Rid);

                    if (lightDevice is not null)
                    {
                        lightDevice.LightResource = Merge(lightDevice.LightResource, data);
                        lightDevice.LastUpdated = DateTimeOffset.Now;
                    }
                }
                else if (data.Type == "grouped_light")
                {
                    var group = Rooms.Values
                        .Union(Zones.Values)
                        .SingleOrDefault(existingGroup => existingGroup.GroupedLight?.Id == data.Id);

                    if (group?.GroupedLight != null)
                    {
                        group.GroupedLight = Merge(group.GroupedLight, data);
                        group.LastUpdated = DateTimeOffset.Now;
                    }
                }
                else if (data.Type == "motion")
                {
                    var motionDevice = Devices
                        .OfType<HueMotionDevice>()
                        .SingleOrDefault(device => device.MotionResource?.Id == data.Id);

                    if (motionDevice is not null)
                    {
                        motionDevice.MotionResource = Merge(motionDevice.MotionResource, data);
                        motionDevice.LastUpdated = DateTimeOffset.Now;
                    }
                }
                else if (data.Type == "temperature")
                {
                    var motionDevice = Devices
                        .OfType<HueMotionDevice>()
                        .SingleOrDefault(device => device.TemperatureResource?.Id == data.Id);

                    if (motionDevice is not null)
                    {
                        motionDevice.TemperatureResource = Merge(motionDevice.TemperatureResource, data);
                        motionDevice.LastUpdated = DateTimeOffset.Now;
                    }
                }
                else if (data.Type == "light_level")
                {
                    var motionDevice = Devices
                        .OfType<HueMotionDevice>()
                        .SingleOrDefault(device => device.LightLevelResource?.Id == data.Id);

                    if (motionDevice is not null)
                    {
                        motionDevice.LightLevelResource = Merge(motionDevice.LightLevelResource, data);
                        motionDevice.LastUpdated = DateTimeOffset.Now;
                    }
                }
                else if (data.Type == "device_power")
                {
                    var motionDevice = Devices
                        .OfType<HueMotionDevice>()
                        .SingleOrDefault(device => device.DevicePowerResource?.Id == data.Id);

                    if (motionDevice is not null)
                    {
                        motionDevice.DevicePowerResource = Merge(motionDevice.DevicePowerResource, data);
                        motionDevice.LastUpdated = DateTimeOffset.Now;
                    }

                    var buttonDevice = Devices
                        .OfType<HueButtonDevice>()
                        .SingleOrDefault(device => device.DevicePowerResource?.Id == data.Id);

                    if (buttonDevice is not null)
                    {
                        buttonDevice.DevicePowerResource = Merge(buttonDevice.DevicePowerResource, data);
                        buttonDevice.LastUpdated = DateTimeOffset.Now;
                    }
                }
                else if (data.Type == "zigbee_connectivity")
                {
                    var device = Devices
                        .SingleOrDefault(device => device.ZigbeeConnectivity?.Id == data.Id);

                    if (device is not null)
                    {
                        device.ZigbeeConnectivity = Merge(device.ZigbeeConnectivity, data);
                        device.LastUpdated = DateTimeOffset.Now;
                    }
                }
            }
        }
    }

    private static T Merge<T>(T currentResource, EventStreamData newPartialResource)
    {
        var currentNode = JsonNode.Parse(JsonSerializer.Serialize(currentResource))!.AsObject();
        var partialNode = JsonNode.Parse(JsonSerializer.Serialize(newPartialResource))!.AsObject();

        MergeObjects(currentNode, partialNode);

        return JsonSerializer.Deserialize<T>(currentNode.ToJsonString())!;
    }

    private static void MergeObjects(JsonObject target, JsonObject patch)
    {
        foreach (var (key, value) in patch)
        {
            if (value is null)
                continue;

            if (value is JsonObject patchChild
                && target[key] is JsonObject targetChild)
            {
                MergeObjects(targetChild, patchChild);
            }
            else
            {
                target[key] = value.DeepClone();
            }
        }
    }

    private static bool DictionaryEquals<T>(Dictionary<string, T> existing, Dictionary<string, T> updated) where T : class
    {
        if (existing.Count != updated.Count)
            return false;

        foreach (var (key, value) in existing)
        {
            if (!updated.TryGetValue(key, out var updatedValue) || !ReferenceEquals(value, updatedValue))
                return false;
        }

        return true;
    }

    public override void Dispose()
    {
        Status = ServiceStatus.Stopped;
        StatusMessage = null;
        IsConnected = false;

        // Route through ResetClient so the client and its HttpClient are released as
        // a pair. Clearing _client alone left _httpClient non-null and alive, so a disposal racing an
        // in-flight operation let GetOrCreateClient build a replacement into abandoned fields.
        // The disposed flag is set under the same lock that reads the client, which is what makes the
        // pair a snapshot. Reading the client and then closing the door separately let an operation
        // racing the shutdown install a replacement in between, and nothing was left to release it.
        // Cancel first. base.Dispose() is what cancels the stopping token, and running it last let the
        // loop start a fresh iteration after the door was closed: it would spend the discovery budget
        // rediscovering the bridge, then fail on the disposed check and overwrite the Stopped status
        // written above with an Error one.
        base.Dispose();

        LocalHueApi? client;
        lock (_clientLock)
        {
            _disposed = true;
            client = _client;
        }

        if (client is not null)
        {
            ResetClient(client);
        }

        _configChangedSignal.Dispose();
    }
}
