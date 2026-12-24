namespace HomeBlaze.Energy.Simulation.House;

/// <summary>
/// The power of all loads of one house step by source. The base load comes first for every source (PV, then battery), and the loads share
/// what is left of PV, then of the battery, then the grid, so a load is charged with what it causes on top of the house.
/// </summary>
/// <param name="Power">Power in W of all loads together.</param>
/// <param name="FromPv">Part of <paramref name="Power"/> in W that comes from the PV.</param>
/// <param name="FromBattery">Part of <paramref name="Power"/> in W that comes from the battery.</param>
internal readonly record struct LoadEnergy(decimal Power, decimal FromPv, decimal FromBattery)
{
    /// <summary>
    /// Part of <see cref="Power"/> in W that comes from the grid.
    /// </summary>
    public decimal FromGrid => Power - FromPv - FromBattery;

    /// <summary>
    /// Divides the consumption of a house step into the base load and the loads.
    /// </summary>
    /// <param name="step">The step.</param>
    /// <param name="basePower">Power in W of the base load, from 0 to <see cref="HouseStep.LoadPower"/>.</param>
    public static LoadEnergy Create(in HouseStep step, decimal basePower)
    {
        var power = step.LoadPower - basePower;
        if (basePower < 0m || power < 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(basePower), basePower, "The base power must be from 0 to the consumption of the step.");
        }

        var battery = Math.Max(0m, step.BatteryPower);
        var pv = step.LoadPower - battery - Math.Max(0m, step.GridPower);
        var basePv = Math.Min(basePower, Math.Max(0m, pv));
        var baseBattery = Math.Min(basePower - basePv, battery);
        var loadPv = Math.Min(power, Math.Max(0m, pv) - basePv);
        var loadBattery = Math.Min(power - loadPv, battery - baseBattery);
        return new LoadEnergy(power, loadPv, loadBattery);
    }

    /// <summary>
    /// The energy of one load over a step. Loads share each source in proportion to their power.
    /// </summary>
    /// <param name="loadPower">Power in W of the load, from 0 to <see cref="Power"/>.</param>
    /// <param name="duration">The length of the step, above 0.</param>
    public EnergySplit Share(decimal loadPower, TimeSpan duration)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(duration, TimeSpan.Zero);

        var energy = loadPower * duration.Ticks / TimeSpan.TicksPerHour;
        if (Power <= 0m)
        {
            return new EnergySplit(0m, 0m, energy);
        }

        // The grid part is the rest, and the other two have few digits, so that decimal rounding cannot break the sum.
        var fromPv = Math.Min(energy, Math.Round(energy * FromPv / Power, 12));
        var fromBattery = Math.Min(energy - fromPv, Math.Round(energy * FromBattery / Power, 12));
        return new EnergySplit(fromPv, fromBattery, energy - fromPv - fromBattery);
    }
}
