using HomeBlaze.Energy.Results;
using HomeBlaze.Energy.Simulation.House;
using HomeBlaze.Energy.Simulation.Recording;
using HomeBlaze.Energy.Simulation.Vehicles;

namespace HomeBlaze.Energy.Simulation.Execution;

/// <summary>
/// Creates the simulated cars of the recorded sessions. A car whose session ended wants the energy it really got. What a car wants that is still
/// plugged in is not known, so it is assumed from its charge level, or from the earlier sessions without one.
/// </summary>
/// <param name="timeline">The timeline of the run.</param>
/// <param name="sessions">All sessions from the start of the simulation to the end of the timeline.</param>
/// <param name="startTime">Start of the simulation.</param>
internal sealed class VehicleFactory(HouseTimeline timeline, IReadOnlyCollection<ChargingSession> sessions, DateTimeOffset startTime)
{
    private const decimal DefaultEnergy = 10_000m;
    private const decimal MinimumEarlierEnergy = 1_000m;

    /// <summary>
    /// Finds the car of a session with its charge level, null when the level is not used for the load.
    /// </summary>
    public PluggedInVehicle? FindVehicle(SimulatedLoad load, ChargingSession session) =>
        load.Vehicles is { } vehicles ? PluggedInVehicle.Create(vehicles, session, GetUnpluggedAt(session)) : null;

    /// <summary>
    /// Creates what the simulated manager knows about the car of a session.
    /// </summary>
    /// <param name="configuredLoad">The load as it is configured.</param>
    /// <param name="load">The load with the number of phases of the car.</param>
    /// <param name="session">The session.</param>
    /// <param name="vehicle">The car from <see cref="FindVehicle"/>.</param>
    public VehicleObserver CreateObserver(SimulatedLoad configuredLoad, SimulatedLoad load, ChargingSession session, PluggedInVehicle? vehicle)
    {
        // A charger only finds out the number of phases when the car charges. Until then the last known one is assumed.
        var lastPhases = GetEarlierSessions(session).LastOrDefault(earlier => earlier.Phases is not null)?.Phases;
        return new VehicleObserver(configuredLoad.WithPhases(lastPhases), load, session, vehicle, GetUnpluggedAt(session));
    }

    /// <summary>
    /// Creates the model of the car of a session.
    /// </summary>
    /// <param name="load">The load with the number of phases of the car.</param>
    /// <param name="session">The session.</param>
    /// <param name="vehicle">The car from <see cref="FindVehicle"/>.</param>
    public VehicleModel Create(SimulatedLoad load, ChargingSession session, PluggedInVehicle? vehicle)
    {
        // A charger can report slightly less than 0 while it is idle.
        var energy = Math.Max(0m, session.Energy);
        var maximumPower = GetMaximumPower(load, session);
        if (session.UnpluggedAt is not null || (HasStoppedCharging(session) && vehicle is not { IsReallyBelowLimit: true }))
        {
            return new VehicleModel(energy, maximumPower);
        }

        // Only earlier sessions, so that the assumption does not change until the session ends.
        var earlier = GetEarlierSessions(session)
            .Where(other => other.ChargingStartedAt is not null && other.Energy >= MinimumEarlierEnergy)
            .ToArray();

        var assumedEnergy = earlier.Length > 0 ? earlier.Average(other => other.Energy) : DefaultEnergy;
        if (session.ChargingStartedAt is null)
        {
            maximumPower = earlier.Length > 0 ? earlier.Average(other => GetMaximumPower(load, other)) : load.PowerModel.MaximumPower;
        }

        return new VehicleModel(Math.Max(energy, GetWantedEnergy(vehicle, assumedEnergy)), maximumPower);
    }

    // A car that the manager has never let charge with more could draw more without it. It is assumed to draw what the cars before did.
    private decimal GetMaximumPower(SimulatedLoad load, ChargingSession session)
    {
        var maximumPower = Math.Max(0m, session.MaximumPower);
        if (session.IsMaximumPowerKnown)
        {
            return maximumPower;
        }

        var known = GetEarlierSessions(session).Where(other => other.ChargingStartedAt is not null && other.IsMaximumPowerKnown).ToArray();
        return Math.Max(maximumPower, known.Length > 0 ? known.Average(other => other.MaximumPower) : load.PowerModel.MaximumPower);
    }

    // It charges up to its limit. Without a known one it charges at least to its minimum level.
    private static decimal GetWantedEnergy(PluggedInVehicle? vehicle, decimal usualEnergy)
    {
        if (vehicle is not { Vehicle: { } settings, LevelAtPlugIn: not null })
        {
            return usualEnergy;
        }

        return vehicle.ChargeLimit is { } limit
            ? vehicle.GetEnergyUntil(limit) ?? usualEnergy
            : Math.Max(usualEnergy, vehicle.GetEnergyUntil(settings.MinimumLevel) ?? 0m);
    }

    /// <summary>
    /// Gets when the car before the one of a session was unplugged. For the first session at the charger it was before the simulation, whose start is
    /// the latest time that it can have been.
    /// </summary>
    public DateTimeOffset GetUnpluggedAt(ChargingSession session) => GetEarlierSessions(session).LastOrDefault()?.UnpluggedAt ?? startTime;

    private IEnumerable<ChargingSession> GetEarlierSessions(ChargingSession session) =>
        sessions.Where(other => other.LoadId == session.LoadId && other.PluggedInAt < session.PluggedInAt);

    // A car that stops for a while although it is plugged in and may charge has what it wants, unless its level says something else.
    private bool HasStoppedCharging(ChargingSession session)
    {
        if (session.ChargingEndedAt is not { } endedAt)
        {
            return false;
        }

        // Power can be reported before the plug in, and a timeline that continues another one starts with the plug in.
        var pausedFrom = endedAt > session.PluggedInAt ? endedAt : session.PluggedInAt;
        var pause = TimeSpan.Zero;
        var chargerIndex = timeline.ChargerIds.IndexOf(session.LoadId);
        for (var index = (int)((pausedFrom - timeline.From) / timeline.Step); index < timeline.Count && pause < SessionResult.MinimumPauseOfFullCar; index++)
        {
            pause += timeline.TryGetStep(index, out _) && !timeline.IsHeldOff(chargerIndex, index) ? timeline.Step : TimeSpan.Zero;
        }

        return pause >= SessionResult.MinimumPauseOfFullCar;
    }
}
