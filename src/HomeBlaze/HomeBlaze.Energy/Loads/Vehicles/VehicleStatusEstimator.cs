using HomeBlaze.Energy.Loads.Vehicles.Levels;
using System.Collections.Immutable;
using HomeBlaze.Energy.Simulation;
using HomeBlaze.Energy.Simulation.Vehicles;

namespace HomeBlaze.Energy.Loads.Vehicles;

/// <summary>
/// Estimates the real charge level of a car that is plugged in. It goes through everything that the car has reported since the plug in again, so it
/// needs no memory of its own and finds a guest also after a restart.
/// </summary>
internal static class VehicleStatusEstimator
{
    /// <param name="session">The open session of the charger.</param>
    /// <param name="vehicle">The car that counts as plugged in.</param>
    /// <param name="latest">The latest reading of the car, or null when it reports none now.</param>
    /// <param name="chargeLimit">The level from 0 to 1 at which the car stops charging, or null when it does not report one.</param>
    /// <param name="now">The current time.</param>
    /// <param name="getLaterEnergy">Gets the energy in Wh since a time that was not recorded yet.</param>
    /// <param name="requestedFastPower">
    /// Whether the last estimate requested full power, or null when that is not known. A level that a car reports in whole percent would otherwise request it
    /// again with every report.
    /// </param>
    public static VehicleLevelEstimate Estimate(
        OpenSession session,
        SimulatedVehicle vehicle,
        VehicleReading? latest,
        decimal? chargeLimit,
        DateTimeOffset now,
        Func<DateTimeOffset, decimal> getLaterEnergy,
        bool? requestedFastPower)
    {
        var state = Replay(session, vehicle);
        state = state with { PluggedInAt = session.Session.PluggedInAt, RequestsFastPower = requestedFastPower ?? state.RequestsFastPower };

        // Only what is recorded can be newer, when the car reports nothing now.
        var isOutdated = latest?.MeasuredAt < state.Reading?.MeasuredAt;
        var input = CreateInput(session, vehicle, state, isOutdated ? null : latest, chargeLimit, now);
        return VehicleLevelEstimator.Estimate(input with { GetChargedEnergySince = since => input.GetChargedEnergySince(since) + getLaterEnergy(since) });
    }

    private static VehicleLevelState Replay(OpenSession session, SimulatedVehicle vehicle)
    {
        var state = new VehicleLevelState();
        if (session.Session.Readings is not { } readings || readings.VehicleName != vehicle.Vehicle.Name)
        {
            return state;
        }

        ImmutableArray<VehicleReading> recorded = readings.AtPlugIn is { } atPlugIn ? [atPlugIn, .. readings.SincePlugIn] : readings.SincePlugIn;
        foreach (var reading in recorded)
        {
            var time = reading.MeasuredAt > session.Session.PluggedInAt ? reading.MeasuredAt : session.Session.PluggedInAt;
            state = VehicleLevelEstimator.Estimate(CreateInput(session, vehicle, state, reading, readings.GetChargeLimit(time), time)).State;
        }

        return state;
    }

    private static VehicleEstimateInput CreateInput(
        OpenSession session, SimulatedVehicle vehicle, VehicleLevelState state, VehicleReading? reading, decimal? chargeLimit, DateTimeOffset now) => new()
    {
        Now = now,
        Reading = reading,
        PluggedInAt = session.Session.PluggedInAt,
        UnpluggedAt = session.UnpluggedAt,
        ReportingDelay = session.Load.Charger.ReportingDelay,
        GetChargedEnergySince = since => session.Session.RecordedEnergy!.GetBetween(since, now),
        Capacity = vehicle.Capacity,
        Efficiency = vehicle.Efficiency,
        ChargeLimit = chargeLimit,
        MinimumLevel = vehicle.MinimumLevel,
        WhenUnknown = session.Load.Vehicles!.WhenUnknown,
        State = state
    };
}
