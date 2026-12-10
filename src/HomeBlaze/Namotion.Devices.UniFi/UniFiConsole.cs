using System.ComponentModel;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.Abstractions.Devices;
using HomeBlaze.Abstractions.Networking;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Attributes;

namespace Namotion.Devices.UniFi;

/// <summary>
/// A UniFi OS console reached through its local Network API with an API key: the devices, clients, networks and
/// Wi-Fi networks of one site. Read only.
/// </summary>
[Category("Network")]
[Description("UniFi OS console with the devices, clients, networks and Wi-Fi networks of its site")]
[DisplayName("UniFi Console")]
[SubjectIcon("Router")]
[InterceptorSubject]
public partial class UniFiConsole : BackgroundService,
    IConfigurable,
    IMonitoredService,
    IConnectionState,
    INetworkHost,
    IHubDevice,
    ITitleProvider,
    IIconProvider,
    ILastUpdatedProvider
{
    /// <summary>
    /// The default <see cref="Name"/>.
    /// </summary>
    public const string DefaultName = "UniFi";

    /// <summary>
    /// The default <see cref="PollingInterval"/>, in seconds.
    /// </summary>
    public const int DefaultPollingIntervalSeconds = 15;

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

    private readonly ILogger<UniFiConsole> _logger;
    private readonly SemaphoreSlim _configurationChanged = new(0, 1);

    public UniFiConsole(ILogger<UniFiConsole> logger)
    {
        _logger = logger;

        Name = DefaultName;
        HostAddress = null;
        ApiKey = null;
        Site = null;
        PublicKeyPin = null;
        PollingInterval = TimeSpan.FromSeconds(DefaultPollingIntervalSeconds);
        RetryInterval = TimeSpan.FromSeconds(DefaultRetryIntervalSeconds);

        IsConnected = false;
        Status = ServiceStatus.Stopped;
        StatusMessage = null;
        LastUpdated = null;
        ApplicationVersion = null;
        MacAddress = null;
        RemoteClientCount = 0;
        Devices = new Dictionary<string, UniFiDevice>(StringComparer.Ordinal);
        Clients = new Dictionary<string, UniFiClient>(StringComparer.Ordinal);
        Networks = new Dictionary<string, UniFiNetwork>(StringComparer.Ordinal);
        WifiNetworks = new Dictionary<string, UniFiWifiNetwork>(StringComparer.Ordinal);
        PresentedPublicKeyPin = null;
        PresentedCertificateFingerprint = null;
    }

    [Configuration]
    public partial string Name { get; set; }

    /// <summary>
    /// The IP address or host name of the console, with a port when it is not 443. Empty stops the subject. An IPv6
    /// zone id is not supported.
    /// </summary>
    [Configuration]
    public partial string? HostAddress { get; set; }

    [Configuration(IsSecret = true)]
    public partial string? ApiKey { get; set; }

    /// <summary>
    /// The name or internal reference (such as <c>default</c>) of the site to read, ignoring case. Empty reads the only
    /// site; a console with several sites needs it.
    /// </summary>
    [Configuration]
    public partial string? Site { get; set; }

    /// <summary>
    /// The Base64 SHA-256 of the trusted certificate's public key. Empty trusts the key the console presents next
    /// and stores it here.
    /// </summary>
    [Configuration]
    public partial string? PublicKeyPin { get; set; }

    [Configuration]
    public partial TimeSpan PollingInterval { get; set; }

    [Configuration]
    public partial TimeSpan RetryInterval { get; set; }

    [State(IsDiscrete = true)]
    public partial bool IsConnected { get; internal set; }

    [State(IsDiscrete = true)]
    public partial ServiceStatus Status { get; internal set; }

    [State]
    public partial string? StatusMessage { get; internal set; }

    [State(Position = 950)]
    public partial DateTimeOffset? LastUpdated { get; internal set; }

    [State(Position = 110)]
    public partial string? ApplicationVersion { get; internal set; }

    /// <summary>
    /// The MAC address of the gateway device, null while the site lists none.
    /// </summary>
    [State(Position = 111)]
    [Category("Network")]
    public partial string? MacAddress { get; internal set; }

    /// <summary>
    /// The number of clients the console lists that are not on this site's networks, such as VPN and Teleport clients.
    /// </summary>
    [State(Position = 112)]
    public partial int RemoteClientCount { get; internal set; }

    /// <summary>
    /// Every device of the site, keyed by upper case MAC address. Owns the device subjects.
    /// </summary>
    [State(Position = 960)]
    public partial Dictionary<string, UniFiDevice> Devices { get; internal set; }

    /// <summary>
    /// Every client the console listed since it started, keyed by upper case MAC address, with the absent ones marked by
    /// <see cref="UniFiClient.IsPresent"/>. Owns the client subjects.
    /// </summary>
    [State(Position = 962)]
    public partial Dictionary<string, UniFiClient> Clients { get; internal set; }

    /// <summary>
    /// The networks of the site, keyed by id. Owns the network subjects.
    /// </summary>
    [State(Position = 961)]
    public partial Dictionary<string, UniFiNetwork> Networks { get; internal set; }

    /// <summary>
    /// The Wi-Fi networks of the site, keyed by id. Owns the Wi-Fi network subjects.
    /// </summary>
    [State(Position = 963)]
    public partial Dictionary<string, UniFiWifiNetwork> WifiNetworks { get; internal set; }

    /// <summary>
    /// The key the console presents while it is not the trusted one; setting it as <see cref="PublicKeyPin"/> trusts it.
    /// </summary>
    [State(Position = 940)]
    [Category("Certificate")]
    public partial string? PresentedPublicKeyPin { get; internal set; }

    /// <summary>
    /// The SHA-256 fingerprint of <see cref="PresentedPublicKeyPin"/>'s certificate, the form browsers show, for
    /// the user to compare before trusting the key.
    /// </summary>
    [State(Position = 941)]
    [Category("Certificate")]
    public partial string? PresentedCertificateFingerprint { get; internal set; }

    [Derived]
    [State(Position = 120)]
    public int DeviceCount => Devices.Count;

    [Derived]
    [State(Position = 121)]
    public int ConnectedDeviceCount
    {
        get
        {
            var count = 0;
            foreach (var device in Devices.Values)
            {
                if (device.IsConnected)
                {
                    count++;
                }
            }

            return count;
        }
    }

    [Derived]
    [State(Position = 130)]
    public int ClientCount => Clients.Count;

    [Derived]
    [State(Position = 131)]
    public int PresentClientCount
    {
        get
        {
            var count = 0;
            foreach (var client in Clients.Values)
            {
                if (client.IsPresent == true)
                {
                    count++;
                }
            }

            return count;
        }
    }

    [Derived]
    public string? Title => string.IsNullOrWhiteSpace(Name) ? DefaultName : Name;

    [Derived]
    public string IconName => "Router";

    [Derived]
    public string? IconColor => IsConnected ? "Success" : null;

    /// <summary>
    /// The clock that stamps a poll and times the waits of the polling loop. Set before the subject starts.
    /// </summary>
    internal TimeProvider TimeProvider { get; set; } = TimeProvider.System;

    /// <summary>
    /// Clients the console has not listed for this many days are forgotten.
    /// </summary>
    internal const int ForgetClientsAfterDays = 30;

    private static readonly TimeSpan KnownClientsRefreshInterval = TimeSpan.FromHours(24);

    private string? _siteId;
    private bool _isKnownClientsDirty;
    private bool _isKnownClientsSaveFailureLogged;
    private DateTimeOffset? _lastKnownClientsSave;

    /// <summary>
    /// Where the clients seen before are kept. Set before the subject starts; while null, the polling loop creates the
    /// store once the subject has a data directory and a canonical path, and keeps nothing until then.
    /// </summary>
    internal IUniFiKnownClientStore? KnownClientStore { get; set; }

    /// <summary>
    /// The id of the site the console resolved, saved with the known clients. Changing it saves them again.
    /// </summary>
    internal string? SiteId
    {
        get => _siteId;
        set
        {
            if (!string.Equals(_siteId, value, StringComparison.Ordinal))
            {
                _siteId = value;
                _isKnownClientsDirty = true;
            }
        }
    }

    private TimeSpan EffectivePollingInterval => GetEffectiveInterval(PollingInterval, DefaultPollingIntervalSeconds);

    private TimeSpan EffectiveRetryInterval => GetEffectiveInterval(RetryInterval, DefaultRetryIntervalSeconds);

    /// <summary>
    /// Returns the configured interval clamped to <see cref="MinimumIntervalSeconds"/> through
    /// <see cref="MaximumIntervalSeconds"/>, or the default when it is zero or negative.
    /// </summary>
    internal static TimeSpan GetEffectiveInterval(TimeSpan configured, int defaultSeconds)
    {
        if (configured <= TimeSpan.Zero)
        {
            return TimeSpan.FromSeconds(defaultSeconds);
        }

        var minimum = TimeSpan.FromSeconds(MinimumIntervalSeconds);
        var maximum = TimeSpan.FromSeconds(MaximumIntervalSeconds);
        if (configured < minimum)
        {
            return minimum;
        }

        return configured > maximum ? maximum : configured;
    }

    /// <inheritdoc />
    public Task ApplyConfigurationAsync(CancellationToken cancellationToken)
    {
        try
        {
            _configurationChanged.Release();
        }
        catch (SemaphoreFullException)
        {
            // A change is already pending.
        }

        return Task.CompletedTask;
    }

    /// <returns>True when the configuration changed within <paramref name="timeout"/>, measured on <see cref="TimeProvider"/>.</returns>
    private async Task<bool> WaitForConfigurationChangeAsync(TimeSpan timeout, CancellationToken stoppingToken)
    {
        if (timeout == Timeout.InfiniteTimeSpan)
        {
            try
            {
                await _configurationChanged.WaitAsync(stoppingToken);
                return true;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return false;
            }
        }

        // A canceled wait never takes the semaphore, so a change released after the timeout stays pending for the next wait.
        using var timeoutSource = new CancellationTokenSource(timeout, TimeProvider);
        using var linkedSource = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, timeoutSource.Token);
        try
        {
            await _configurationChanged.WaitAsync(linkedSource.Token);
            return true;
        }
        catch (OperationCanceledException) when (linkedSource.IsCancellationRequested)
        {
            return false;
        }
    }
}
