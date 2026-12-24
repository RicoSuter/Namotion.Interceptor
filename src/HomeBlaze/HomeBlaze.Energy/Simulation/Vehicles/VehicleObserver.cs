using System.Collections.Immutable;
using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Loads.Vehicles;
using HomeBlaze.Energy.Loads.Vehicles.Levels;
using HomeBlaze.Energy.Simulation.Recording;
using HomeBlaze.Energy.Simulation.Execution;

namespace HomeBlaze.Energy.Simulation.Vehicles;

/// <summary>
/// Follows one session with the eyes of the simulated manager. The simulated car reports its level at the times at which the real one did, and the manager
/// knows nothing about it in between. It knows the number of phases from the moment the car charges.
/// </summary>
/// <param name="loadAtPlugIn">The load with the number of phases that the manager assumes before the car charges.</param>
/// <param name="load">The load with the number of phases of the car.</param>
/// <param name="session">The session.</param>
/// <param name="vehicle">The car, or null when the level is not used for the load.</param>
/// <param name="unpluggedAt">When the car before was unplugged.</param>
internal sealed class VehicleObserver(
    SimulatedLoad loadAtPlugIn, SimulatedLoad load, ChargingSession session, PluggedInVehicle? vehicle, DateTimeOffset unpluggedAt)
{
    // Starts with every session, so there is nothing to keep about it at a checkpoint: the readings from before the plug in are read again.
    private VehicleLevelState _state = new();
    private VehicleReading? _reading = session.Readings?.AtPlugIn;
    private int _reportCount;

    // The energy that the car had got when it reported its last two readings since the plug in, which the estimator compares.
    private (DateTimeOffset Time, decimal ChargedEnergy)? _report;
    private (DateTimeOffset Time, decimal ChargedEnergy)? _reportBefore;

    /// <summary>
    /// Observes the load at the start of a step.
    /// </summary>
    /// <param name="now">Start of the step.</param>
    /// <param name="power">Power in W that the load drew in the step before.</param>
    /// <param name="chargedEnergy">Energy in Wh that the simulated car has got since the plug in.</param>
    /// <param name="state">The state of the last decision.</param>
    public LoadObservation Observe(DateTimeOffset now, decimal power, decimal chargedEnergy, LoadState state)
    {
        var (level, requestsFastPower) = load.Vehicles is { } vehicles ? ObserveLevel(now, chargedEnergy, vehicles.WhenUnknown) : default;
        return new LoadObservation(chargedEnergy > 0m ? load : loadAtPlugIn, IsPluggedIn: true, power, state, level, requestsFastPower);
    }

    private (decimal? Level, bool RequestsFastPower) ObserveLevel(DateTimeOffset now, decimal chargedEnergy, WhenUnknown whenUnknown)
    {
        if (vehicle?.Vehicle is not { } settings || session.Readings is not { } readings)
        {
            return (null, whenUnknown == WhenUnknown.Fast);
        }

        if (GetReportedLevel(now, chargedEnergy, vehicle, readings.SincePlugIn) is { } reportedLevel)
        {
            _reading = new VehicleReading(reportedLevel, now);
            (_reportBefore, _report) = (_report, (now, chargedEnergy));
        }

        var estimate = VehicleLevelEstimator.Estimate(new VehicleEstimateInput
        {
            Now = now,
            Reading = _reading,
            PluggedInAt = session.PluggedInAt,
            UnpluggedAt = unpluggedAt,
            ReportingDelay = load.Charger.ReportingDelay,
            GetChargedEnergySince = time => chargedEnergy - GetChargedEnergyUntil(time),
            Capacity = settings.Capacity,
            Efficiency = settings.Efficiency,
            ChargeLimit = readings.GetChargeLimit(now),
            MinimumLevel = settings.MinimumLevel,
            WhenUnknown = whenUnknown,
            State = _state
        });

        _state = estimate.State;
        return (estimate.Level, estimate.RequestsFastPower);
    }

    // Null when the car has reported nothing since the last step.
    private decimal? GetReportedLevel(DateTimeOffset now, decimal chargedEnergy, PluggedInVehicle pluggedIn, ImmutableArray<VehicleReading> readings)
    {
        VehicleReading? latest = null;
        while (_reportCount < readings.Length && readings[_reportCount].MeasuredAt <= now)
        {
            latest = readings[_reportCount++];
        }

        if (latest is null)
        {
            return null;
        }

        // Until the real car charges, its level is the one without any charging, so only what the simulated car has got is added. Afterwards the recorded
        // level contains the real charging, which has nothing to do with the simulated car.
        var level = session.ChargingStartedAt is { } chargingStartedAt && latest.MeasuredAt >= chargingStartedAt
            ? pluggedIn.ReportedLevelAtPlugIn
            : latest.Level;
        return level is { } known ? pluggedIn.GetLevel(known, chargedEnergy) : null;
    }

    private decimal GetChargedEnergyUntil(DateTimeOffset time)
    {
        if (time >= _report?.Time)
        {
            return _report.Value.ChargedEnergy;
        }

        return time >= _reportBefore?.Time ? _reportBefore.Value.ChargedEnergy : 0m;
    }
}
