using HomeBlaze.Energy.Allocation.Inputs;

namespace HomeBlaze.Energy.Surplus;

/// <summary>
/// Calculates the PV surplus that is available to loads.
/// </summary>
internal static class SurplusCalculator
{
    /// <summary>
    /// Calculates the surplus in W from the grid and battery readings.
    /// </summary>
    /// <param name="reading">The measured power flows.</param>
    /// <param name="options">The site settings.</param>
    /// <param name="loadPowerOnSurplus">
    /// The power in W that all loads with <see cref="LoadInput.FollowsSurplus"/> draw, which counts as available. The property decides, not the
    /// last decision: a load also counts while it stops, is kept at its minimum or runs from the battery, or when it was in another mode one
    /// cycle ago. Pass what the loads really draw at the time of the grid reading, never their setpoints: a setpoint that is higher than the
    /// real draw would invent surplus.
    /// </param>
    /// <exception cref="ArgumentException">Battery power and level are not both set or both null.</exception>
    public static SurplusResult Calculate(SiteReading reading, SiteOptions options, decimal loadPowerOnSurplus)
    {
        ArgumentNullException.ThrowIfNull(reading);
        ArgumentNullException.ThrowIfNull(options);

        if (reading.BatteryPower.HasValue != reading.BatteryLevel.HasValue)
        {
            throw new ArgumentException("Battery power and battery level must both be set or both be null.", nameof(reading));
        }

        var surplus = -reading.GridPower + loadPowerOnSurplus - options.ResidualPower;
        if (reading.BatteryPower is not { } batteryPower || reading.BatteryLevel is not { } level)
        {
            return new SurplusResult(surplus, BatteryRule.NoBattery);
        }

        var discharge = Math.Max(0m, batteryPower);
        var charge = Math.Max(0m, -batteryPower);

        decimal batteryTerm;
        if (level >= options.PriorityLevel)
        {
            batteryTerm = discharge > 0m ? discharge : -charge;
        }
        else
        {
            var reserved = options.MaximumBatteryChargePower is { } maximum
                ? Math.Max(0m, maximum - charge)
                : 0m;
            batteryTerm = reserved + discharge;
        }

        return new SurplusResult(surplus - batteryTerm, GetBatteryRule(level, options));
    }

    private static BatteryRule GetBatteryRule(decimal level, SiteOptions options)
    {
        if (options.BufferStartLevel < 1m && level >= options.BufferStartLevel)
        {
            return BatteryRule.StartsLoads;
        }

        if (options.BufferLevel < 1m && level >= options.BufferLevel)
        {
            return BatteryRule.KeepsLoadsRunning;
        }

        return level >= options.PriorityLevel ? BatteryRule.SharesWithLoads : BatteryRule.ChargesFirst;
    }
}
