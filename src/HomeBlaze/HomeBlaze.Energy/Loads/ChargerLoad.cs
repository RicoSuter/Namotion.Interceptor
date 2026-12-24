using System.ComponentModel;
using System.Globalization;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Devices.Energy;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Loads.Chargers;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Loads.Vehicles;
using HomeBlaze.Energy.Simulation;
using HomeBlaze.Energy.Simulation.Recording.Sources;
using HomeBlaze.Energy.Simulation.Setup;
using HomeBlaze.Energy.Site;
using HomeBlaze.Storage.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Tracking.Parent;

namespace HomeBlaze.Energy.Loads;

/// <summary>
/// An electric vehicle charger. It offers the lowest to the maximum current in steps of 1 A.
/// </summary>
[DisplayName("Vehicle charger")]
[SubjectIcon("EvStation")]
[ExcludeFromCreation]
[InterceptorSubject]
public partial class ChargerLoad : FlexibleLoadAdapter
{
    /// <summary>
    /// The maximum current per phase in A without a <see cref="MaximumCurrent"/> when the charger does not report it either.
    /// </summary>
    public const decimal DefaultMaximumCurrent = 16m;

    /// <summary>
    /// The lowest current per phase in A that the standard IEC 61851 allows a charger to offer. It is used as long as a charger does not report its own.
    /// </summary>
    public const decimal StandardMinimumCurrent = 6m;

    /// <summary>
    /// The longest allowed <see cref="ReportingDelay"/>.
    /// </summary>
    public static readonly TimeSpan MaximumReportingDelay = TimeSpan.FromHours(1);

    private const int DefaultPhases = 3;

    private readonly Lock _selectionLock = new();
    private readonly ChargerSteering _steering;
    private volatile VehicleTracker _vehicleTracker;
    private volatile ChargerLimits _limits = new(Phases: null, MaximumCurrent: null, MinimumCurrent: null);

    /// <summary>
    /// Creates a load without a charger.
    /// </summary>
    public ChargerLoad()
    {
        _steering = new ChargerSteering(this);
        _vehicleTracker = new VehicleTracker(this);
        Phases = DefaultPhases;
        ReportingDelay = DefaultReportingDelay;
        ReturnToOptimizeOnUnplug = true;
        Vehicles = new Dictionary<string, VehicleConfiguration>();
    }

    /// <summary>
    /// The path of the charger.
    /// </summary>
    [Configuration]
    [SubjectPath(typeof(IVehicleChargerState))]
    public partial string? ChargerPath { get; set; }

    /// <summary>
    /// The number of phases, 1 or 3, as long as the charger has not reported them. 3 by default. A simulation uses the last known number for its
    /// whole time.
    /// </summary>
    [Configuration]
    public partial int Phases { get; set; }

    /// <summary>
    /// The maximum current per phase in A, not below the lowest one that the charger can offer. Without a value it is the one that the installation allows
    /// according to the charger, or 16 when the charger does not report it.
    /// </summary>
    /// <remarks>
    /// Without a value, the manager also never lets a car charge with more than the maximum current that is set at the charger, because this can be what
    /// protects the fuse. With a value, it uses up to this one, also when less is set at the charger. The simulation does not know what is set there.
    /// </remarks>
    [Configuration]
    public partial decimal? MaximumCurrent { get; set; }

    /// <summary>
    /// The longest time after which a change at the charger is visible in HomeBlaze, from zero to one hour. 3 min by default. Chargers behind a
    /// cloud need more than the interval in which they are polled.
    /// </summary>
    [Configuration]
    public partial TimeSpan ReportingDelay { get; set; }

    /// <summary>
    /// Whether the mode goes from <see cref="FlexibleLoadMode.Normal"/> back to <see cref="FlexibleLoadMode.Optimize"/> when the car is unplugged, so that
    /// charging at once only counts for one car. True by default. Only used while the manager controls the load. It never changes
    /// <see cref="FlexibleLoadMode.Off"/>.
    /// </summary>
    [Configuration]
    public partial bool ReturnToOptimizeOnUnplug { get; set; }

    /// <summary>
    /// The cars that charge here by name, none by default. With a car, the manager charges it to its minimum level first. A single car counts as plugged
    /// in here unless the owner picks a guest, and with several the owner picks the one that is plugged in.
    /// </summary>
    /// <remarks>
    /// The simulation does not know what the owner would have picked. It uses the car that reported a plug or a charging for at least half of the time, and
    /// the level is unknown when this fits none or several of them.
    /// </remarks>
    [Configuration]
    public partial Dictionary<string, VehicleConfiguration> Vehicles { get; set; }

    /// <summary>
    /// How a car charges while its charge level is not known, <see cref="WhenUnknown.SurplusOnly"/> by default. Only used with <see cref="Vehicles"/>.
    /// </summary>
    [Configuration]
    public partial WhenUnknown WhenUnknown { get; set; }

    /// <summary>
    /// The car that the owner has picked, or null without one. Use <see cref="SelectVehicleAsync"/> and <see cref="SelectGuestAsync"/> to change it. It is
    /// part of the configuration so that it survives a restart.
    /// </summary>
    [Configuration]
    public partial VehicleSelection? VehicleSelection { get; set; }

    /// <summary>
    /// The car that really seems to be plugged in: the only one of <see cref="Vehicles"/>, or the one of several that has reported a plug or a charging for at
    /// least half of the time. One that has reported its plug at another charger does not count. Null when this fits none or several of them, and while no car
    /// is plugged in.
    /// </summary>
    [State("Detected Vehicle", Position = 7)]
    public partial string? DetectedVehicle { get; internal set; }

    /// <summary>
    /// Whether the car that is plugged in is none of <see cref="Vehicles"/>, because they have reported that they are plugged in at another charger.
    /// </summary>
    internal partial bool AreVehiclesElsewhere { get; set; }

    /// <summary>
    /// The car that counts as plugged in with the charge level that it really has, as of the end of the simulated time. Null while no car is plugged in, for a
    /// guest, and when it is not clear which car it is.
    /// </summary>
    public partial VehicleStatus? VehicleStatus { get; internal set; }

    /// <summary>
    /// The level from 0 to 1 of <see cref="VehicleStatus"/>, or null when it is not known.
    /// </summary>
    [Derived]
    [State("Vehicle Level", Unit = StateUnit.Percent, IsEstimated = true, Position = 6)]
    public decimal? VehicleLevel => VehicleStatus?.Level;

    /// <summary>
    /// The name of the car that counts as plugged in here: the picked one, or without a choice the only one of <see cref="Vehicles"/> or the
    /// <see cref="DetectedVehicle"/>. Null for a guest, and while it is not clear which of several cars it is.
    /// </summary>
    [Derived]
    [State("Assumed Vehicle", Position = 5)]
    public string? AssumedVehicle => VehicleSelection switch
    {
        { Name: null } => null,
        { Name: var name } when Vehicles.ContainsKey(name) => name,
        _ when Vehicles.Count == 1 && !AreVehiclesElsewhere => Vehicles.Keys.Single(),
        _ => DetectedVehicle is { } detected && Vehicles.ContainsKey(detected) ? detected : null
    };

    /// <summary>
    /// The clock of the manager.
    /// </summary>
    internal TimeProvider TimeProvider => FindManager()?.TimeProvider ?? TimeProvider.System;

    /// <summary>
    /// The voltage of a phase in V.
    /// </summary>
    internal decimal Voltage => FindManager()?.Site.Voltage ?? EnergySite.DefaultVoltage;

    /// <summary>
    /// Finds out which car is plugged in, and what charge level it has.
    /// </summary>
    internal VehicleTracker VehicleTracker => _vehicleTracker;

    internal override bool? IsPluggedIn => FindCharger()?.IsPluggedIn;

    /// <summary>
    /// Finds the lowest current per phase in A that a charger says it can offer. Null without one that the standard allows.
    /// </summary>
    public static decimal? FindMinimumCurrent(IVehicleChargerCurrentLimitState? charger) =>
        charger?.MinimumChargingCurrentLimit is >= StandardMinimumCurrent and var current ? current : null;

    /// <summary>
    /// Picks the car that is plugged in, or is plugged in next. The choice holds until that car is unplugged.
    /// </summary>
    /// <param name="name">The name of the car in <see cref="Vehicles"/>.</param>
    /// <param name="cancellationToken">Cancels saving the choice.</param>
    /// <exception cref="ArgumentException">There is no car with this name.</exception>
    /// <exception cref="InvalidOperationException">
    /// No car is configured, the load is not part of an energy manager, or the choice could not be saved. In the last case it holds until a restart.
    /// </exception>
    [Operation(Title = "Select Vehicle", Icon = "DirectionsCar")]
    public async Task SelectVehicleAsync(string name, CancellationToken cancellationToken)
    {
        ThrowIfNoVehicle();
        if (!Vehicles.ContainsKey(name))
        {
            throw new ArgumentException($"There is no car '{name}'. The cars are '{string.Join("', '", Vehicles.Keys)}'.", nameof(name));
        }

        await SelectAsync(name, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Says that a car is plugged in, or is plugged in next, that is none of <see cref="Vehicles"/>. Its charge level is unknown. The choice holds until
    /// that car is unplugged.
    /// </summary>
    /// <param name="cancellationToken">Cancels saving the choice.</param>
    /// <exception cref="InvalidOperationException">
    /// No car is configured, the load is not part of an energy manager, or the choice could not be saved. In the last case it holds until a restart.
    /// </exception>
    [Operation(Title = "Select Guest", Icon = "Person")]
    public async Task SelectGuestAsync(CancellationToken cancellationToken)
    {
        ThrowIfNoVehicle();
        await SelectAsync(name: null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Removes the picked car when a car was unplugged since it was picked. An unplugging that is reported within the <see cref="ReportingDelay"/> after the
    /// choice can have been before it, when the owner has changed the cars and picked the new one at once.
    /// </summary>
    /// <param name="lastUnpluggedAt">When a car was last unplugged here, or null when that is not known.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    internal async Task EndSelectionAsync(DateTimeOffset? lastUnpluggedAt, CancellationToken cancellationToken)
    {
        lock (_selectionLock)
        {
            if (VehicleSelection is not { } selection || !(lastUnpluggedAt > selection.SelectedAt + ReportingDelay))
            {
                return;
            }

            VehicleSelection = null;
        }

        // When this is not saved, the next update after a restart ends the choice again.
        await TrySaveAsync(cancellationToken).ConfigureAwait(false);
    }

    internal override SimulatedLoad CreateSimulatedLoad(string name, RecordedPaths paths, decimal voltage) =>
        SimulatedChargerFactory.Create(name, this, paths, voltage);

    internal override void CopyStateFrom(FlexibleLoadAdapter other)
    {
        base.CopyStateFrom(other);
        if (other is ChargerLoad charger && charger.ChargerPath == ChargerPath)
        {
            _limits = charger._limits;
            _steering.CopyStateFrom(charger._steering);
            DetectedVehicle = charger.DetectedVehicle;
            VehicleStatus = charger.VehicleStatus;
            AreVehiclesElsewhere = charger.AreVehiclesElsewhere;

            // An editor can have read the configuration before the owner picked a car.
            if (VehicleSelection is null || charger.VehicleSelection?.SelectedAt > VehicleSelection.SelectedAt)
            {
                VehicleSelection = charger.VehicleSelection;
            }

            // Last, because it shows the car of this load from now on.
            _vehicleTracker = charger._vehicleTracker;
            _vehicleTracker.MoveTo(this);
        }
    }

    /// <inheritdoc />
    public override bool? CanBeControlled() => FindCharger() is { } charger ? ChargerCommands.IsSteerable(charger) : null;

    internal override ISteeredLoad FindLoad() => _steering;

    internal override IInterceptorSubject? FindDevice() => FindCharger() as IInterceptorSubject;

    /// <summary>
    /// Changes the mode from <see cref="FlexibleLoadMode.Normal"/> back to <see cref="FlexibleLoadMode.Optimize"/> and saves it.
    /// </summary>
    internal Task ReturnToOptimizeAsync(CancellationToken cancellationToken)
    {
        Mode = FlexibleLoadMode.Optimize;
        return TrySaveAsync(cancellationToken);
    }

    internal override LoadPowerSource FindPower() => LoadPowerSource.Create(ChargerPath, FindSubject(ChargerPath), ReportingDelay);

    /// <summary>
    /// Finds the path in the history of a property of a device, or null when it is not known.
    /// </summary>
    internal string? FindHistoryPath(object device, string propertyName) => FindManager() is { } manager && device is IInterceptorSubject subject
        ? new RecordedPaths(manager.PathResolver, manager).FindOwn(subject, propertyName)
        : null;

    /// <summary>
    /// Finds the charger, or null without one, for example while its device is still loading.
    /// </summary>
    internal IVehicleChargerState? FindCharger() => FindSubject(ChargerPath) as IVehicleChargerState;

    /// <summary>
    /// Gets the last known limits of the charger, with what it reports now.
    /// </summary>
    internal ChargerLimits UpdateLimits(IVehicleChargerState? charger) => _limits = _limits.Update(charger);

    /// <summary>
    /// Gets the maximum current per phase in A.
    /// </summary>
    internal decimal GetMaximumCurrent(ChargerLimits limits) =>
        MaximumCurrent ?? Math.Max(limits.MaximumCurrent ?? DefaultMaximumCurrent, limits.LowestCurrent);

    private void ThrowIfNoVehicle()
    {
        if (Vehicles.Count == 0)
        {
            throw new InvalidOperationException("There is no choice, because no car is configured.");
        }
    }

    private async Task SelectAsync(string? name, CancellationToken cancellationToken)
    {
        var manager = this.TryGetFirstParent<EnergyManager>() ?? throw new InvalidOperationException("The load is not part of an energy manager.");
        lock (_selectionLock)
        {
            VehicleSelection = new VehicleSelection { Name = name, SelectedAt = manager.TimeProvider.GetUtcNow() };
        }

        _vehicleTracker.Publish();
        if (!await TrySaveAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("The choice could not be saved. It holds, but is lost with a restart.");
        }
    }

    private async Task<bool> TrySaveAsync(CancellationToken cancellationToken) =>
        this.TryGetFirstParent<IConfigurationWriter>() is { } writer
        && await writer.WriteConfigurationAsync(this, cancellationToken).ConfigureAwait(false);

    // A configuration file may hold an explicit null.
    partial void OnVehiclesChanging(ref Dictionary<string, VehicleConfiguration> newValue, ref bool cancel) =>
        newValue ??= new Dictionary<string, VehicleConfiguration>();
}
