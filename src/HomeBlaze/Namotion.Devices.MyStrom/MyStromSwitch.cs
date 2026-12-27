using System.Buffers;
using System.ComponentModel;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.Abstractions.Devices;
using HomeBlaze.Abstractions.Networking;
using HomeBlaze.Abstractions.Sensors;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Namotion.Devices.MyStrom.Model;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Hosting;
using Namotion.Interceptor.Registry.Attributes;

namespace Namotion.Devices.MyStrom;

[Category("Switches")]
[Description("myStrom WiFi Switch with power metering, temperature sensing, and relay control")]
[DisplayName("myStrom switch")]
[SubjectIcon("Power")]
[InterceptorSubject]
public partial class MyStromSwitch :
    IConfigurable,
    IMonitoredService,
    ITitleProvider,
    IIconProvider,
    ILastUpdatedProvider,
    IConnectionState,
    IPowerRelay,
    IPowerMeter,
    ITemperatureSensor,
    INetworkAdapter,
    INetworkHost,
    IUptimeState,
    ISubjectHostedServiceFactory
{
    // They can add a user name, path, query or fragment to a URL.
    private static readonly SearchValues<char> InvalidHostAddressCharacters = SearchValues.Create("/\\?#@");

    // Waited on by the poller. A subject nobody activated has no waiter.
    internal readonly SemaphoreSlim ConfigurationChanged = new(0, 1);

    // Bounds the polling reads only, because operations may be blocking calls that legitimately take longer.
    // Without it a switch that accepts the connection but never answers holds the last values for the 100 seconds of the HttpClient default.
    internal TimeSpan PollRequestTimeout { get; init; } = TimeSpan.FromSeconds(10);

    // Read when the service is created. The default client neither follows redirects nor uses a proxy, so that the API
    // token never reaches another host.
    internal Func<HttpClient> CreateHttpClient { get; set; } = MyStromHttpClient.Create;

    private MyStromPoller? _activeService;

    [Configuration]
    public partial string Name { get; set; }

    [Configuration]
    public partial string? HostAddress { get; set; }

    /// <summary>The API token set in the web interface of the switch, or <c>null</c> when the switch has none.</summary>
    [Configuration(IsSecret = true)]
    public partial string? ApiToken { get; set; }

    [Configuration]
    public partial bool AllowTurnOff { get; set; }

    [Configuration]
    public partial TimeSpan PollingInterval { get; set; }

    [Configuration]
    public partial TimeSpan RetryInterval { get; set; }

    [State(IsDiscrete = true)]
    public partial bool IsConnected { get; internal set; }

    [State(IsDiscrete = true)]
    public partial ServiceStatus Status { get; internal set; }

    // Tracked, so that the derived properties that read it change when it is fetched or reset.
    internal partial MyStromSwitchInformation? Information { get; set; }

    [State]
    public partial string? StatusMessage { get; internal set; }

    [State(Position = 950)]
    public partial DateTimeOffset? LastUpdated { get; internal set; }

    [State(IsDiscrete = true)]
    public partial bool? IsOn { get; internal set; }

    [State(Unit = StateUnit.Watt)]
    public partial decimal? MeasuredPower { get; internal set; }

    [State(Unit = StateUnit.WattHour, IsCumulative = true)]
    public partial decimal? TotalImportedEnergy { get; internal set; }

    [Derived]
    public decimal? TotalExportedEnergy => null;

    [State(Unit = StateUnit.DegreeCelsius)]
    public partial decimal? Temperature { get; internal set; }

    [Category("Device")]
    public partial TimeSpan? Uptime { get; internal set; }

    [Derived]
    public string? Title => string.IsNullOrEmpty(Name) ? HostAddress : Name;

    [Derived]
    public string IconName => "Power";

    [Derived]
    public string? IconColor => IsOn switch
    {
        true => "Success",
        false => "Error",
        _ => null
    };

    [Derived]
    [State]
    public string? MacAddress => Information?.Mac;

    [Derived]
    [State]
    public string? IpAddress => Information?.Ip;

    [Derived]
    [State]
    public string? SubnetMask => Information?.Mask;

    [Derived]
    [State]
    public string? Gateway => Information?.Gateway;

    [Derived]
    [State(Position = 401)]
    [Category("Device")]
    public string? DeviceType => Information?.Type;

    [Derived]
    [State(Position = 402)]
    [Category("Device")]
    public string? FirmwareVersion => Information?.Version;

    public bool? IsWireless => true;
    public int? SignalStrength => null;

    [Derived]
    [PropertyAttribute("TurnOn", KnownAttributes.IsEnabled)]
    public bool TurnOn_IsEnabled => IsConnected && IsOn != true;

    [Derived]
    [PropertyAttribute("TurnOff", KnownAttributes.IsEnabled)]
    public bool TurnOff_IsEnabled => IsConnected && IsOn == true && AllowTurnOff;

    public MyStromSwitch()
    {
        Name = string.Empty;
        HostAddress = null;
        ApiToken = null;
        AllowTurnOff = true;
        PollingInterval = TimeSpan.FromSeconds(15);
        RetryInterval = TimeSpan.FromSeconds(30);

        IsConnected = false;
        Status = ServiceStatus.Stopped;
        StatusMessage = null;
        LastUpdated = null;
        IsOn = null;
        MeasuredPower = null;
        TotalImportedEnergy = null;
        Temperature = null;
        Uptime = null;
    }

    /// <summary>
    /// Gets the address of the web interface of a switch. It is always an http address, without a user name.
    /// </summary>
    /// <param name="hostAddress">The IP address or host name of the switch, optionally with a port, as in <see cref="HostAddress"/>.</param>
    /// <returns>The address, or <c>null</c> when <paramref name="hostAddress"/> is empty or anything else.</returns>
    public static Uri? GetWebInterfaceAddress(string? hostAddress)
    {
        var address = hostAddress?.Trim();
        if (string.IsNullOrEmpty(address) ||
            address.AsSpan().ContainsAny(InvalidHostAddressCharacters) ||
            address.Any(char.IsWhiteSpace))
        {
            return null;
        }

        // Text after the bracket of an IPv6 address is a path, also without a slash.
        return Uri.TryCreate($"http://{address}/", UriKind.Absolute, out var uri) && uri.AbsolutePath == "/" ? uri : null;
    }

    [Operation(Title = "Turn On", Icon = "PowerSettingsNew", Position = 1)]
    public Task TurnOnAsync(CancellationToken cancellationToken)
        => GetActiveService().SetRelayAsync(true, cancellationToken);

    [Operation(Title = "Turn Off", Icon = "PowerOff", Position = 2)]
    public Task TurnOffAsync(CancellationToken cancellationToken)
        => AllowTurnOff ? GetActiveService().SetRelayAsync(false, cancellationToken) : Task.CompletedTask;

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken = default)
    {
        try { ConfigurationChanged.Release(); }
        catch (SemaphoreFullException) { }

        return Task.CompletedTask;
    }

    IHostedService ISubjectHostedServiceFactory.CreateHostedService(IServiceProvider serviceProvider)
        => new MyStromPoller(this, CreateHttpClient, serviceProvider.GetService<ILogger<MyStromPoller>>());

    internal void SetActiveService(MyStromPoller service) => Volatile.Write(ref _activeService, service);

    // Compare and exchange, so a poller that finishes after its successor started does not clear it.
    internal void ClearActiveService(MyStromPoller service) => Interlocked.CompareExchange(ref _activeService, null, service);

    private MyStromPoller GetActiveService()
        => Volatile.Read(ref _activeService)
            ?? throw new InvalidOperationException(
                "The switch is not running. Start it, or register it with AddMyStromSwitch, before invoking an operation.");
}
