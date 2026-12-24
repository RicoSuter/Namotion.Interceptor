using HomeBlaze.Abstractions.Devices.Vehicles;
using HomeBlaze.Energy.Loads.Vehicles.Levels;
using HomeBlaze.Energy.Results;
using HomeBlaze.Energy.Simulation;
using HomeBlaze.Energy.Simulation.Recording;
using HomeBlaze.Energy.Simulation.Recording.Sources;
using HomeBlaze.Energy.Simulation.Vehicles;

namespace HomeBlaze.Energy.Loads.Vehicles;

/// <summary>
/// Finds out which car is plugged in at a wallbox and estimates the charge level that it really has, once for the page and the control. The recorded session
/// counts whenever there is one. What the control has seen itself only counts until then, for example right after a plug in or a restart, and without a history.
/// </summary>
/// <param name="load">The load of the wallbox, which shows the result until <see cref="MoveTo"/>.</param>
internal sealed class VehicleTracker(ChargerLoad load)
{
    // The control sees the plug at other moments than the steps of the history.
    private static readonly TimeSpan Tolerance = TimeSpan.FromSeconds(30);

    // The simulation, the control and a choice of the owner can come at the same time.
    private readonly Lock _lock = new();
    private OpenSession? _recorded;
    private DateTimeOffset? _recordedUntil;
    private FollowedSession? _followed;

    // When a car has left for so long that the next one can be another one.
    private DateTimeOffset? _leftAt;
    private ChargerLoad _load = load;

    /// <summary>
    /// Whether the car needs full power now, because it is below its minimum level, or because its level is not known and the settings say so.
    /// </summary>
    public bool RequestsFastPower { get; private set; }

    /// <summary>
    /// Takes the recorded session.
    /// </summary>
    /// <param name="session">The session of the car that is still plugged in, or null without one.</param>
    /// <param name="until">The end of the recorded time.</param>
    public void SetRecorded(OpenSession? session, DateTimeOffset until)
    {
        lock (_lock)
        {
            (_recorded, _recordedUntil) = (session, until);
            Publish();
        }
    }

    /// <summary>
    /// Forgets the recorded session, because there are no results anymore.
    /// </summary>
    public void ForgetRecorded()
    {
        lock (_lock)
        {
            (_recorded, _recordedUntil) = (null, null);
            Publish();
        }
    }

    /// <summary>
    /// Takes what the control has seen in a step.
    /// </summary>
    /// <returns>The same with the car and the state of the new estimate, for the next step.</returns>
    public FollowedSession Follow(FollowedSession session)
    {
        lock (_lock)
        {
            _followed = session;

            // For the history, a car that was only unplugged for a moment is still the same one.
            if (session.PluggedInAt - session.UnpluggedAt >= SessionReader.MinimumUnpluggedTime - Tolerance)
            {
                _leftAt = session.UnpluggedAt;
            }

            Publish();
            return _followed;
        }
    }

    /// <summary>
    /// Forgets what the control has seen, because it does not follow the wallbox anymore.
    /// </summary>
    public void EndFollowing()
    {
        lock (_lock)
        {
            _followed = null;
            Publish();
        }
    }

    /// <summary>
    /// Shows what the car has reported since, or that the owner has picked another one.
    /// </summary>
    public void Publish()
    {
        lock (_lock)
        {
            var session = IsOutdated() ? null : _recorded;
            PublishVehicle(session);
            PublishLevel(session);
        }
    }

    /// <summary>
    /// Goes on for the load that replaces the present one, because the settings were saved. The control still has the former one until its next step, and can
    /// end with it.
    /// </summary>
    public void MoveTo(ChargerLoad next)
    {
        lock (_lock)
        {
            _load = next;
        }
    }

    // Whether the recorded session is the one of the car before. The history only shows that some minutes later.
    private bool IsOutdated() => _recorded is { } recorded && _leftAt > recorded.Session.PluggedInAt
        && !(_recordedUntil >= _leftAt + GetLongestEnd(recorded) + Tolerance);

    // Late power of a car also belongs to its session.
    private static TimeSpan GetLongestEnd(OpenSession recorded) => recorded.Load.Charger.ReportingDelay > SessionReader.MinimumUnpluggedTime
        ? recorded.Load.Charger.ReportingDelay
        : SessionReader.MinimumUnpluggedTime;

    private void PublishVehicle(OpenSession? session)
    {
        // After a restart, it is the same car as before until the history says more.
        var isFollowedOnly = _recordedUntil is null && _followed is { PluggedInAt: not null };
        _load.DetectedVehicle = isFollowedOnly ? _followed!.VehicleName : session?.Session.Readings?.VehicleName;

        // A single car counts as plugged in without any report, so it is only missing when it is at another wallbox. The session says nothing about a car that
        // was added since.
        _load.AreVehiclesElsewhere = session is { Session.Readings: null } && _load.Vehicles.Count == 1 && FindRecorded(session, _load.Vehicles.Keys.Single()) is not null;
    }

    private void PublishLevel(OpenSession? session)
    {
        if (!IsPluggedIn(session))
        {
            (_load.VehicleStatus, RequestsFastPower) = (null, false);
            return;
        }

        var name = _load.AssumedVehicle;
        var estimate = name is null ? null : Estimate(name, session);
        _load.VehicleStatus = estimate is null ? null : CreateStatus(name!, estimate);
        RequestsFastPower = estimate?.RequestsFastPower ?? _load is { Vehicles.Count: > 0, WhenUnknown: WhenUnknown.Fast };
        _followed = _followed is null ? null : _followed with { VehicleName = name, State = estimate?.State ?? new VehicleLevelState() };
    }

    // A session only ends when a car is unplugged for some minutes. Meanwhile the car rightly says that it is not plugged in.
    private bool IsPluggedIn(OpenSession? session) => _load.IsPluggedIn != false && (session is not null || _followed is { PluggedInAt: not null });

    private VehicleLevelEstimate? Estimate(string name, OpenSession? session)
    {
        var vehicle = FindVehicle(name);
        var reading = vehicle is null ? null : LiveVehicle.Read(vehicle);
        var chargeLimit = vehicle is null ? null : LiveVehicle.ReadChargeLimit(vehicle);
        var now = _load.TimeProvider.GetUtcNow();
        if (FindRecorded(session, name) is not { } recorded)
        {
            return EstimateFollowed(name, reading, chargeLimit, now);
        }

        // The present settings, because the simulation can need long to use them, or can fail.
        var requestedFastPower = _followed?.VehicleName == name ? _followed.State.RequestsFastPower : (bool?)null;
        var (present, settings) = HasValidSettings(name) ? ApplySettings(session!, recorded.Vehicle, name) : (session!, recorded);
        return VehicleStatusEstimator.Estimate(present, settings, reading, chargeLimit, now, GetEnergyAfterRecording, requestedFastPower);
    }

    private IVehicleChargingState? FindVehicle(string name) =>
        _load.Vehicles[name] is { VehiclePath: { } path } ? _load.FindSubject(path) as IVehicleChargingState : null;

    // Null without a session, and for a car that was added or got another address since. What was recorded then belongs to another car.
    private SimulatedVehicle? FindRecorded(OpenSession? session, string name)
    {
        var recorded = session?.Load.Vehicles?.Vehicles.FirstOrDefault(vehicle => vehicle.Vehicle.Name == name);
        return recorded is null || (FindVehicle(name) is { } present && !IsSame(present, recorded.Vehicle)) ? null : recorded;
    }

    private bool IsSame(IVehicleChargingState present, RecordedVehicle recorded) =>
        _load.FindHistoryPath(present, nameof(IVehicleChargingState.BatteryLevel)) is not { } path || path == recorded.LevelPath;

    private bool HasValidSettings(string name) =>
        _load.Vehicles[name] is { Capacity: > 0m, Efficiency: > 0m and <= 1m, MinimumLevel: >= 0m and <= 1m }
        && _load.ReportingDelay >= TimeSpan.Zero && _load.ReportingDelay <= ChargerLoad.MaximumReportingDelay;

    private (OpenSession Session, SimulatedVehicle Vehicle) ApplySettings(OpenSession session, RecordedVehicle vehicle, string name)
    {
        var settings = _load.Vehicles[name];
        var charger = session.Load.Charger;
        var present = session.Load with
        {
            Charger = new RecordedCharger(charger.Id, charger.ChargingPowerPath, charger.IsPluggedInPath, _load.ReportingDelay),
            Vehicles = session.Load.Vehicles! with { WhenUnknown = _load.WhenUnknown }
        };
        return (
            session with { Load = present },
            new SimulatedVehicle(vehicle, settings.Capacity!.Value * EnergyCost.WattHoursPerKilowattHour, settings.Efficiency, settings.MinimumLevel));
    }

    private VehicleLevelEstimate? EstimateFollowed(string name, VehicleReading? reading, decimal? chargeLimit, DateTimeOffset now)
    {
        if (_followed is not { } followed || !HasValidSettings(name))
        {
            return null;
        }

        var settings = _load.Vehicles[name];
        return VehicleLevelEstimator.Estimate(new VehicleEstimateInput
        {
            Now = now,
            Reading = reading,
            PluggedInAt = followed.PluggedInAt,
            UnpluggedAt = followed.UnpluggedAt,
            ReportingDelay = _load.ReportingDelay,
            GetChargedEnergySince = followed.GetChargedEnergySince,
            Capacity = settings.Capacity!.Value * EnergyCost.WattHoursPerKilowattHour,
            Efficiency = settings.Efficiency,
            ChargeLimit = chargeLimit,
            MinimumLevel = settings.MinimumLevel,
            WhenUnknown = _load.WhenUnknown,
            State = followed.VehicleName == name ? followed.State : new VehicleLevelState()
        });
    }

    // The results are up to some minutes old, or older while they cannot be calculated.
    private decimal GetEnergyAfterRecording(DateTimeOffset since) =>
        _followed?.GetChargedEnergySince(_recordedUntil > since ? _recordedUntil.Value : since) ?? 0m;

    private static VehicleStatus CreateStatus(string name, VehicleLevelEstimate estimate) => new(
        name,
        estimate.Level is { } level ? decimal.Round(level, 4) : null,
        estimate.UnknownReason,
        estimate.Reading?.MeasuredAt,
        decimal.Round(estimate.ChargedEnergy));
}
