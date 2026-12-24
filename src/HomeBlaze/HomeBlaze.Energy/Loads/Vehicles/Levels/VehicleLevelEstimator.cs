namespace HomeBlaze.Energy.Loads.Vehicles.Levels;

/// <summary>
/// Estimates the charge level of a car from its latest reading and the energy charged since, and decides whether it needs full power to reach
/// its minimum level.
/// </summary>
internal static class VehicleLevelEstimator
{
    private const decimal Hysteresis = 0.005m;

    /// <summary>Returns the estimate for one cycle. The <see cref="VehicleLevelEstimate.State"/> belongs into the input of the next cycle.</summary>
    public static VehicleLevelEstimate Estimate(VehicleEstimateInput input)
    {
        var state = input.State.PluggedInAt == input.PluggedInAt
            ? input.State
            : input.State with { PluggedInAt = input.PluggedInAt, OtherCar = new OtherCarState(), RequestsFastPower = false };

        state = ApplyReading(input, state);

        var chargedEnergy = state.Reading is { } reading ? input.GetChargedEnergySince(reading.MeasuredAt) : 0m;
        var unknownReason = GetUnknownReason(input, state, chargedEnergy);
        var level = unknownReason is null && state.Reading is not null ? GetLevel(input, state.Reading, chargedEnergy) : (decimal?)null;

        return new VehicleLevelEstimate(level, unknownReason, chargedEnergy, state with { RequestsFastPower = RequestsFastPower(input, state, level) });
    }

    private static VehicleLevelState ApplyReading(VehicleEstimateInput input, VehicleLevelState state)
    {
        // The same reading keeps its time. A time in the future would otherwise move along with every cycle, and the energy charged until then
        // would be lost.
        if (input.Reading is not { } reported || reported == state.ReportedReading)
        {
            return state;
        }

        var reading = reported.MeasuredAt > input.Now ? reported with { MeasuredAt = input.Now } : reported;
        return state with
        {
            ReportedReading = reported,
            Reading = reading,
            OtherCar = OtherCarRule.ApplyReading(input, state.OtherCar, state.Reading, reading)
        };
    }

    private static VehicleLevelUnknownReason? GetUnknownReason(VehicleEstimateInput input, VehicleLevelState state, decimal chargedEnergy)
    {
        if (state.Reading is not { } reading)
        {
            return VehicleLevelUnknownReason.NoReading;
        }

        if (OtherCarRule.GetReason(input, state.OtherCar) is { } otherCar)
        {
            return otherCar;
        }

        if (reading.MeasuredAt < input.UnpluggedAt)
        {
            return VehicleLevelUnknownReason.UnpluggedSinceReading;
        }

        return chargedEnergy * input.Efficiency > input.Capacity ? VehicleLevelUnknownReason.TooMuchEnergy : null;
    }

    /// <summary>The level after energy in Wh was charged since a reading, up to the charge limit.</summary>
    internal static decimal GetLevel(VehicleEstimateInput input, VehicleReading reading, decimal chargedEnergy) =>
        GetLevel(reading.Level, chargedEnergy * input.Efficiency / input.Capacity, input.ChargeLimit);

    /// <summary>The level after a rise, up to the charge limit or 1 when it is null.</summary>
    internal static decimal GetLevel(decimal level, decimal rise, decimal? chargeLimit) =>
        // The limit can be lowered below the level that the car already has.
        Math.Max(level, Math.Min(level + rise, chargeLimit ?? 1m));

    private static bool RequestsFastPower(VehicleEstimateInput input, VehicleLevelState state, decimal? level)
    {
        if (input.PluggedInAt is null)
        {
            return false;
        }

        if (level is null)
        {
            return input.WhenUnknown == WhenUnknown.Fast;
        }

        // A car at its charge limit takes nothing more, so it would request the power forever when the limit is below the end of the hysteresis.
        var end = state.RequestsFastPower ? input.MinimumLevel + Hysteresis : input.MinimumLevel;
        return level < Math.Min(end, input.ChargeLimit ?? 1m);
    }
}
