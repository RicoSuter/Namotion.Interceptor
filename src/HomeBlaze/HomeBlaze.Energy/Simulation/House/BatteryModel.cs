namespace HomeBlaze.Energy.Simulation.House;

/// <summary>
/// A house battery that works as a self-consumption inverter: a surplus charges it, a deficit discharges it, and it never exchanges
/// energy with the grid. Immutable, every step returns the new state. Missing options and an energy below 0 throw an <see cref="ArgumentException"/>.
/// </summary>
/// <param name="Options">The properties of the battery.</param>
/// <param name="Energy">Energy in Wh that is stored, from 0. Above the capacity, the battery only discharges.</param>
internal readonly record struct BatteryModel(BatteryOptions Options, decimal Energy)
{
    /// <summary>
    /// The properties of the battery.
    /// </summary>
    public BatteryOptions Options { get; } = Options ?? throw new ArgumentNullException(nameof(Options));

    /// <summary>
    /// Energy in Wh that is stored.
    /// </summary>
    public decimal Energy { get; private init; } = Energy >= 0m
        ? Energy
        : throw new ArgumentOutOfRangeException(nameof(Energy), Energy, "The energy must not be below 0.");

    /// <summary>
    /// Level from 0 to 1.
    /// </summary>
    public decimal Level => Energy / Options.Capacity;

    /// <summary>
    /// Lets the battery absorb a surplus or cover a deficit for the duration.
    /// A step that fills or empties the battery reports the average power over the whole step, so that no energy is invented or lost.
    /// </summary>
    /// <param name="surplus">Power in W that the house has left, above 0 charges and below 0 discharges.</param>
    /// <param name="duration">The length of the step, above 0.</param>
    /// <param name="power">Average power in W at the connection to the house, positive when discharging.</param>
    /// <returns>The state after the step.</returns>
    public BatteryModel Step(decimal surplus, TimeSpan duration, out decimal power)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(duration, TimeSpan.Zero);

        power = 0m;
        if (surplus == 0m)
        {
            return this;
        }

        var hours = duration.Ticks / (decimal)TimeSpan.TicksPerHour;
        var efficiency = Options.OneWayEfficiency;

        if (surplus > 0m)
        {
            var charge = Math.Min(surplus, Options.MaximumChargePower);
            var storable = Math.Max(0m, Options.Capacity - Energy);
            var stored = charge * hours * efficiency;
            if (stored > storable)
            {
                stored = storable;
                charge = storable / (hours * efficiency);
            }

            power = -charge;
            return this with { Energy = Energy + stored };
        }

        var discharge = Math.Min(-surplus, Options.MaximumDischargePower);
        var available = Math.Max(0m, Energy - Options.Capacity * Options.ReserveLevel);
        var withdrawn = discharge * hours / efficiency;
        if (withdrawn > available)
        {
            withdrawn = available;
            discharge = available * efficiency / hours;
        }

        power = discharge;
        return this with { Energy = Energy - withdrawn };
    }
}
