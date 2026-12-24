using System.ComponentModel;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Configuration.Notifications;
using HomeBlaze.Energy.Control;
using HomeBlaze.Energy.Control.Notices;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Results;
using HomeBlaze.Energy.Simulation;
using HomeBlaze.Energy.Site;
using HomeBlaze.Services;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Energy;

/// <summary>
/// Gives the surplus of a PV to flexible loads. It shows what this saves by replaying the recorded days in a simulated house, and it only controls the
/// devices when both <see cref="Mode"/> and <see cref="IsEnabled"/> say so.
/// </summary>
/// <remarks>
/// The results are calculated from the history only. A restart calculates them again, which can change them when a value was recorded later than the
/// reporting delay of the loads: until then it was not seen. The simulation uses the current configuration for its whole time, except
/// the modes of the loads, for which it uses the recorded ones.
/// </remarks>
[Category("Energy")]
[Description("Simulates with the recorded days what charging cars with solar surplus would save, and controls the wallboxes when it is switched on.")]
[DisplayName("Energy manager")]
[SubjectIcon("SolarPower")]
[InterceptorSubject]
public partial class EnergyManager : BackgroundService, IConfigurable, IMonitoredService, ITitleProvider, IIconProvider
{
    /// <summary>
    /// How many days before the present one the simulation starts without a <see cref="SimulationStart"/>.
    /// </summary>
    public const int DefaultSimulatedDays = 30;

    /// <summary>
    /// What an energy manager without a <see cref="Title"/> is called.
    /// </summary>
    public const string DefaultTitle = "Energy manager";

    private readonly SimulationWorker _worker;
    private TaskCompletionSource _configurationChange = CreateSignal();

    /// <summary>
    /// Creates an energy manager. The services come from dependency injection.
    /// </summary>
    /// <param name="pathResolver">Resolves the paths of the configuration.</param>
    /// <param name="timeProvider">The clock. Its local time zone is the one of the tariff and of the days of the results.</param>
    /// <param name="applicationLifetime">Tells when the host stops, so that the devices are given back before they stop as well. Null without a host.</param>
    /// <param name="logger">The logger.</param>
    public EnergyManager(
        SubjectPathResolver pathResolver, TimeProvider timeProvider, IHostApplicationLifetime? applicationLifetime, ILogger<EnergyManager> logger)
    {
        TimeProvider = timeProvider;
        PathResolver = pathResolver;
        _worker = new SimulationWorker(this, pathResolver, timeProvider, logger);
        ControlWorker = new ControlWorker(this, applicationLifetime, logger);

        Site = new EnergySite();
        Circuits = new Dictionary<string, CircuitConfiguration>();
        Loads = new Dictionary<string, FlexibleLoadAdapter>();
        Timing = new TimingConfiguration();
        Tariff = new TariffConfiguration();
        NotifyAbout = NotificationTopics.Problems;
        NotificationTargets = [];
        ControlNotices = [];
        Status = ServiceStatus.Stopped;
    }

    /// <inheritdoc />
    [Configuration]
    public partial string? Title { get; set; }

    /// <summary>
    /// Whether the manager only simulates, which is the default, or also controls the loads.
    /// </summary>
    [Configuration]
    public partial EnergyManagerMode Mode { get; set; }

    /// <summary>
    /// The main switch of the control, off by default. Only used in mode <see cref="EnergyManagerMode.Active"/>. The simulation does not depend on it.
    /// </summary>
    /// <remarks>When it is switched off, all devices get back what their owner has set, except those of loads in mode Off, which stay off.</remarks>
    [Configuration]
    public partial bool IsEnabled { get; set; }

    /// <summary>
    /// The first local day of the simulation. Without a value it is the day 30 days ago, so the simulation starts again at every midnight. It
    /// starts later when history has not recorded anything before.
    /// </summary>
    [Configuration]
    public partial DateOnly? SimulationStart { get; set; }

    /// <summary>
    /// The meters and batteries of the house.
    /// </summary>
    [Configuration]
    public partial EnergySite Site { get; set; }

    /// <summary>
    /// The circuits that limit the loads, by the name that loads and other circuits refer to.
    /// </summary>
    [Configuration]
    public partial Dictionary<string, CircuitConfiguration> Circuits { get; set; }

    /// <summary>
    /// The loads by name. The name is part of their paths and of the results.
    /// </summary>
    [Configuration]
    public partial Dictionary<string, FlexibleLoadAdapter> Loads { get; set; }

    /// <summary>
    /// How fast loads react to the surplus, unless a load has its own timing.
    /// </summary>
    [Configuration]
    public partial TimingConfiguration Timing { get; set; }

    /// <summary>
    /// The prices.
    /// </summary>
    [Configuration]
    public partial TariffConfiguration Tariff { get; set; }

    /// <summary>
    /// What the owner gets messages about while the manager controls the loads, <see cref="NotificationTopics.Problems"/> by default.
    /// </summary>
    [Configuration]
    public partial NotificationTopics NotifyAbout { get; set; }

    /// <summary>
    /// The paths of the subjects that deliver the messages, each an <see cref="HomeBlaze.Abstractions.Messaging.INotificationPublisher"/>. Without any, all
    /// of the installation do.
    /// </summary>
    [Configuration]
    public partial string[] NotificationTargets { get; set; }

    /// <summary>
    /// What the house would have cost less with the manager in the whole simulated time, see <see cref="SimulationComparison.Saving"/>.
    /// </summary>
    [State("Saving", Unit = StateUnit.Currency, IsEstimated = true, Position = 1)]
    [Category("Saving")]
    public partial decimal? Saving { get; internal set; }

    /// <summary>
    /// Start of the simulated time of the results.
    /// </summary>
    [State("Simulated From", Position = 10)]
    [Category("Simulation")]
    public partial DateTimeOffset? SimulatedFrom { get; internal set; }

    /// <summary>
    /// End of the simulated time of the results. It follows the present with the longest reporting delay of the loads.
    /// </summary>
    [State("Simulated Until", Position = 11, IsHistorized = false)]
    [Category("Simulation")]
    public partial DateTimeOffset? SimulatedUntil { get; internal set; }

    /// <summary>
    /// The number of days for which all values were recorded, with parts of days.
    /// </summary>
    [State("Covered Days", Position = 12)]
    [Category("Simulation")]
    public partial decimal? CoveredDays { get; internal set; }

    /// <summary>
    /// The share from 0 to 1 of the simulated time for which all values were recorded. Only this time counts in the results. When a value is
    /// missing for more than 5 % of the time, <see cref="StatusMessage"/> names it.
    /// </summary>
    [State("Covered Share", Unit = StateUnit.Percent, Position = 13)]
    [Category("Simulation")]
    public partial decimal? CoveredShare { get; internal set; }

    /// <summary>
    /// How much from 0 to 1 of the time until now is calculated. Below 1 the results are still those before the last change.
    /// </summary>
    [State(Unit = StateUnit.Percent, Position = 14, IsHistorized = false)]
    [Category("Simulation")]
    public partial decimal? Progress { get; internal set; }

    /// <summary>
    /// All results in one object that belong together, with those of every day and every charging session, the course
    /// of the last days with the decisions for every car, null without results.
    /// </summary>
    /// <remarks>No state, because all these lists are of no use as text or in history.</remarks>
    public partial SimulationComparison? Comparison { get; internal set; }

    /// <summary>
    /// Whether the manager controls the loads now.
    /// </summary>
    [State("Control", IsDiscrete = true, Position = 40)]
    [Category("Control")]
    public partial ControlState Control { get; internal set; }

    /// <summary>
    /// What the owner should know about the control, such as a missing meter or an invalid setting, or null.
    /// </summary>
    [State("Control Message", Position = 41)]
    [Category("Control")]
    public partial string? ControlMessage { get; internal set; }

    /// <summary>
    /// What <see cref="ControlMessage"/> contains, one by one for a page.
    /// </summary>
    /// <remarks>No state, because it says nothing new as text or in history.</remarks>
    public partial ControlNotice[] ControlNotices { get; internal set; }

    /// <summary>
    /// Whether the manager controls the loads now, for the history. Null until history records, because it only notices changes after that.
    /// </summary>
    /// <remarks>The results use it to know in which time the recorded house was one with the manager.</remarks>
    [State("Controls Loads", IsDiscrete = true, Position = 42)]
    [Category("Control")]
    public partial bool? IsControlling { get; internal set; }

    /// <inheritdoc />
    [State(IsDiscrete = true, Position = 910)]
    public partial ServiceStatus Status { get; internal set; }

    /// <inheritdoc />
    [State(Position = 911)]
    public partial string? StatusMessage { get; internal set; }

    /// <inheritdoc />
    public string? IconName => "SolarPower";

    /// <inheritdoc />
    [Derived]
    public string? IconColor => Status switch
    {
        ServiceStatus.Running => "Success",
        ServiceStatus.Error => "Error",
        _ => null
    };

    /// <summary>
    /// Gets the <see cref="Title"/>, or what a manager without one is called.
    /// </summary>
    public string GetTitle() => string.IsNullOrWhiteSpace(Title) ? DefaultTitle : Title;

    /// <summary>
    /// Whether the control is switched on. Both settings are needed.
    /// </summary>
    public bool IsControlSwitchedOn() => IsEnabled && Mode != EnergyManagerMode.Simulation;

    /// <summary>
    /// Controls the loads.
    /// </summary>
    internal ControlWorker ControlWorker { get; }

    /// <summary>
    /// The clock of the manager.
    /// </summary>
    internal TimeProvider TimeProvider { get; }

    /// <summary>
    /// Resolves the paths of the configuration, relative ones from the manager.
    /// </summary>
    internal SubjectPathResolver PathResolver { get; }

    /// <inheritdoc />
    public Task ApplyConfigurationAsync(CancellationToken cancellationToken)
    {
        Interlocked.Exchange(ref _configurationChange, CreateSignal()).TrySetResult();
        ControlWorker.Notify();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            // Next to each other, so that a long simulation never holds up the control.
            await Task.WhenAll(
                _worker.RunAsync(() => Volatile.Read(ref _configurationChange).Task, stoppingToken),
                Task.Run(() => ControlWorker.RunAsync(stoppingToken), CancellationToken.None)).ConfigureAwait(false);
        }
        finally
        {
            Status = ServiceStatus.Stopped;
            StatusMessage = null;
        }
    }

    // The continuation is the simulation, which must not run in the call that changes the configuration.
    private static TaskCompletionSource CreateSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    // Also without a saved configuration, for example by an automation.
    partial void OnModeChanged(EnergyManagerMode newValue) => ControlWorker?.Notify();

    partial void OnControlChanged(ControlState newValue) => _worker?.RecordControl();

    partial void OnIsEnabledChanged(bool newValue) => ControlWorker?.Notify();

    // A configuration file may hold an explicit null.
    partial void OnSiteChanging(ref EnergySite newValue, ref bool cancel) => newValue ??= new EnergySite();

    partial void OnCircuitsChanging(ref Dictionary<string, CircuitConfiguration> newValue, ref bool cancel) =>
        newValue ??= new Dictionary<string, CircuitConfiguration>();

    partial void OnTimingChanging(ref TimingConfiguration newValue, ref bool cancel) => newValue ??= new TimingConfiguration();

    partial void OnNotificationTargetsChanging(ref string[] newValue, ref bool cancel) => newValue ??= [];

    partial void OnTariffChanging(ref TariffConfiguration newValue, ref bool cancel) => newValue ??= new TariffConfiguration();

    // A saved configuration replaces the loads. The new ones keep the results, so that history sees no gap.
    partial void OnLoadsChanging(ref Dictionary<string, FlexibleLoadAdapter> newValue, ref bool cancel)
    {
        newValue ??= new Dictionary<string, FlexibleLoadAdapter>();

        // Before they are visible, because the control must find their devices also while they are being attached.
        foreach (var load in newValue.Values)
        {
            load?.BindTo(this);
        }

        if (Loads is not { } current)
        {
            return;
        }

        foreach (var (name, load) in newValue)
        {
            if (load is not null && current.TryGetValue(name, out var previous) && previous is not null && !ReferenceEquals(previous, load))
            {
                load.CopyStateFrom(previous);
            }
        }
    }
}
