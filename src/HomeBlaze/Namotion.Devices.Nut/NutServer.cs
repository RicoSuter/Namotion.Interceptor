using System.ComponentModel;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.Abstractions.Devices;
using HomeBlaze.Abstractions.Networking;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Namotion.Devices.Nut.Connection;
using Namotion.Interceptor.Attributes;

namespace Namotion.Devices.Nut;

/// <summary>
/// A Network UPS Tools server (<c>upsd</c>) with the UPS it monitors, polled over TCP. Read only.
/// </summary>
[Category("Energy")]
[Description("Network UPS Tools server with the UPS it monitors, read only")]
[DisplayName("NUT Server")]
[SubjectIcon("BatteryChargingFull")]
[InterceptorSubject]
public partial class NutServer : BackgroundService,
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
    public const string DefaultName = "NUT Server";

    /// <summary>
    /// The default <see cref="Port"/>, the port <c>upsd</c> listens on.
    /// </summary>
    public const int DefaultPort = 3493;

    /// <summary>
    /// The default <see cref="PollingInterval"/>, in seconds.
    /// </summary>
    public const int DefaultPollingIntervalSeconds = 10;

    /// <summary>
    /// The default <see cref="RetryInterval"/>, in seconds.
    /// </summary>
    public const int DefaultRetryIntervalSeconds = 30;

    /// <summary>
    /// The shortest <see cref="PollingInterval"/> and <see cref="RetryInterval"/>, in seconds; a shorter one is raised to it.
    /// </summary>
    public const int MinimumIntervalSeconds = 1;

    /// <summary>
    /// The longest <see cref="PollingInterval"/> and <see cref="RetryInterval"/>, in seconds; a longer one is lowered to it.
    /// </summary>
    public const int MaximumIntervalSeconds = 3600;

    private readonly NutConnectionLoop _connectionLoop;

    public NutServer(ILogger<NutServer> logger)
    {
        _connectionLoop = new NutConnectionLoop(this, logger);

        Name = DefaultName;
        HostAddress = null;
        Port = DefaultPort;
        Username = null;
        Password = null;
        PollingInterval = TimeSpan.FromSeconds(DefaultPollingIntervalSeconds);
        RetryInterval = TimeSpan.FromSeconds(DefaultRetryIntervalSeconds);

        IsConnected = false;
        Status = ServiceStatus.Stopped;
        StatusMessage = null;
        ClearServerState();
    }

    [Configuration]
    public partial string Name { get; set; }

    /// <summary>
    /// The host name or IP address of <c>upsd</c>, without a port. Empty stops the subject.
    /// </summary>
    [Configuration]
    public partial string? HostAddress { get; set; }

    /// <summary>
    /// The TCP port of <c>upsd</c>, 1 to 65535.
    /// </summary>
    [Configuration]
    public partial int Port { get; set; }

    /// <summary>
    /// The user of <c>upsd.users</c> to log in as; the subject logs in only when both this and <see cref="Password"/>
    /// are set. Reading needs no login on most servers.
    /// </summary>
    [Configuration]
    public partial string? Username { get; set; }

    /// <summary>
    /// The password of <see cref="Username"/>. NUT sends it in plain text.
    /// </summary>
    [Configuration(IsSecret = true)]
    public partial string? Password { get; set; }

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

    /// <summary>
    /// Every UPS of the server, keyed by its NUT name. Owns the UPS subjects. Replaced when the set of names changes,
    /// never mutated.
    /// </summary>
    [State(Position = 960)]
    public partial Dictionary<string, NutUps> Devices { get; internal set; }

    [Derived]
    [State(Position = 120)]
    public int DeviceCount => Devices.Count;

    [Derived]
    public string? Title => string.IsNullOrWhiteSpace(Name) ? DefaultName : Name;

    [Derived]
    public string IconName => "BatteryChargingFull";

    [Derived]
    public string? IconColor => IsConnected ? "Success" : null;

    /// <summary>
    /// The clock that stamps a poll and times the connect, the requests and the waits of the polling loop. Set before
    /// the subject starts.
    /// </summary>
    internal TimeProvider TimeProvider { get; set; } = TimeProvider.System;

    internal TimeSpan EffectivePollingInterval => GetEffectiveInterval(PollingInterval, DefaultPollingIntervalSeconds);

    internal TimeSpan EffectiveRetryInterval => GetEffectiveInterval(RetryInterval, DefaultRetryIntervalSeconds);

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
        _connectionLoop.NotifyConfigurationChanged();
        return Task.CompletedTask;
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => _connectionLoop.RunAsync(stoppingToken);

    /// <summary>
    /// Clears what was read from the server. Called by the constructor and by the polling loop only.
    /// </summary>
    internal void ClearServerState()
    {
        Devices = new Dictionary<string, NutUps>(StringComparer.Ordinal);
        LastUpdated = null;
    }
}
