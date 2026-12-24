namespace HomeBlaze.Energy.Loads.Vehicles.Levels;

/// <summary>
/// Decides from the readings of a car whether another car is plugged in at the charger. Later readings can take that
/// back: a report of a plug, or a level that follows the charged energy after all.
/// </summary>
internal static class OtherCarRule
{
    private const decimal LargestDifference = 0.15m;
    private const decimal SmallestExpectedRise = 0.15m;

    /// <summary>
    /// The average power in W between two readings from which on the car counts as charging. Below what a charger offers at least (about 1.4 kW),
    /// and above a standby power or a short charge within days, which do not make up for what a parked car loses.
    /// </summary>
    private const decimal SmallestChargingPower = 500m;

    /// <summary>The state after a new reading.</summary>
    /// <param name="input">The input of the cycle.</param>
    /// <param name="state">The state before the reading.</param>
    /// <param name="previous">The reading before, or null without one.</param>
    /// <param name="reading">The new reading.</param>
    public static OtherCarState ApplyReading(VehicleEstimateInput input, OtherCarState state, VehicleReading? previous, VehicleReading reading)
    {
        if (input.PluggedInAt is not { } pluggedInAt || reading.MeasuredAt < pluggedInAt)
        {
            return state;
        }

        state = ApplyPlug(state, reading, pluggedInAt + input.ReportingDelay);

        // After a reading from before the plug in the car can have been driven, so a lower level proves nothing.
        return previous is null || previous.MeasuredAt < pluggedInAt
            ? state with { FirstLevel = reading.Level }
            : CompareLevel(input, state, previous, reading);
    }

    /// <summary>
    /// Why the car is not the one at the charger in this cycle, or null while nothing speaks against it. When the car itself is unplugged, it
    /// can report that before the charger does, so its report counts only after the reporting delay.
    /// </summary>
    public static VehicleLevelUnknownReason? GetReason(VehicleEstimateInput input, OtherCarState state)
    {
        if (input.Now >= state.NotPluggedInSince + input.ReportingDelay)
        {
            return VehicleLevelUnknownReason.NotPluggedIn;
        }

        return state.IsLevelOfOtherCar ? VehicleLevelUnknownReason.OtherCar : null;
    }

    private static OtherCarState ApplyPlug(OtherCarState state, VehicleReading reading, DateTimeOffset pluggedInForSure) => reading.IsPluggedIn switch
    {
        true => state with { NotPluggedInSince = null },
        false when reading.MeasuredAt > pluggedInForSure => state with
        {
            NotPluggedInSince = state.NotPluggedInSince ?? GetLater(pluggedInForSure, reading.PlugChangedAt ?? reading.MeasuredAt)
        },
        _ => state
    };

    private static DateTimeOffset GetLater(DateTimeOffset first, DateTimeOffset second) => first > second ? first : second;

    private static OtherCarState CompareLevel(VehicleEstimateInput input, OtherCarState state, VehicleReading previous, VehicleReading reading)
    {
        // Missing when the previous reading was seen before the charger reported the plug in.
        var firstLevel = state.FirstLevel ?? previous.Level;

        // Between the times of the measurements, because a late reading is far below what the car has by now.
        var energy = input.GetChargedEnergySince(previous.MeasuredAt) - input.GetChargedEnergySince(reading.MeasuredAt);
        var rise = reading.Level - previous.Level;
        if (energy <= 0m || energy < SmallestChargingPower * (decimal)(reading.MeasuredAt - previous.MeasuredAt).TotalHours)
        {
            // A parked car loses charge, which says nothing. A rise still counts, because a car can report it after the charging paused.
            var expectedUntilNow = GetExpectedRise(input, state, firstLevel);
            state = state with { FirstLevel = firstLevel, Rise = Limit(state.Rise + Math.Max(rise, 0m), expectedUntilNow) };
            return state with { IsLevelOfOtherCar = state.IsLevelOfOtherCar && IsRiseMissing(state, expectedUntilNow) };
        }

        state = state with { FirstLevel = firstLevel, ChargedEnergy = state.ChargedEnergy + energy };
        var expectedRise = GetExpectedRise(input, state, firstLevel);
        state = state with { Rise = Limit(state.Rise + rise, expectedRise) };
        var isFarBelow = reading.Level < VehicleLevelEstimator.GetLevel(input, previous, energy) - LargestDifference;
        return state with
        {
            IsLevelOfOtherCar = IsRiseMissing(state, expectedRise) && (state.IsLevelOfOtherCar || isFarBelow || expectedRise >= SmallestExpectedRise)
        };
    }

    /// <summary>The rise that the energy since the first reading explains, up to the charge limit, from 0.</summary>
    private static decimal GetExpectedRise(VehicleEstimateInput input, OtherCarState state, decimal firstLevel)
    {
        var roomToLimit = Math.Max(0m, (input.ChargeLimit ?? 1m) - firstLevel);
        return Math.Min(state.ChargedEnergy * input.Efficiency / input.Capacity, roomToLimit);
    }

    // What is above comes from charging elsewhere and must not stand for energy that another car gets later.
    private static decimal Limit(decimal rise, decimal expectedRise) => Math.Min(rise, expectedRise);

    private static bool IsRiseMissing(OtherCarState state, decimal expectedRise) => state.Rise < expectedRise / 2m;
}
