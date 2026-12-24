namespace HomeBlaze.Energy.Simulation.House;

/// <summary>
/// A car that wants a certain amount of energy. Immutable, every step returns the new state. A negative value throws an <see cref="ArgumentOutOfRangeException"/>.
/// </summary>
/// <param name="RemainingEnergy">Energy in Wh that the car still wants, from 0.</param>
/// <param name="MaximumPower">Maximum power in W that the car draws, from 0.</param>
public readonly record struct VehicleModel(decimal RemainingEnergy, decimal MaximumPower)
{
    private const decimal SmallestEnergy = 0.000001m;

    /// <summary>
    /// Energy in Wh that the car still wants.
    /// </summary>
    public decimal RemainingEnergy { get; private init; } = RemainingEnergy >= 0m
        ? RemainingEnergy
        : throw new ArgumentOutOfRangeException(nameof(RemainingEnergy), RemainingEnergy, "The energy must not be below 0.");

    /// <summary>
    /// Maximum power in W that the car draws.
    /// </summary>
    public decimal MaximumPower { get; } = MaximumPower >= 0m
        ? MaximumPower
        : throw new ArgumentOutOfRangeException(nameof(MaximumPower), MaximumPower, "The power must not be below 0.");

    /// <summary>
    /// Lets the car draw from the offered power for the duration. It draws the smaller of the offered power and its maximum,
    /// nothing when nothing remains, and in its last step only the remaining energy.
    /// </summary>
    /// <param name="offeredPower">Power in W that the charger offers, from 0.</param>
    /// <param name="duration">The length of the step, above 0.</param>
    /// <param name="power">Average power in W that the car draws over the step.</param>
    /// <returns>The state after the step.</returns>
    public VehicleModel Step(decimal offeredPower, TimeSpan duration, out decimal power)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offeredPower);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(duration, TimeSpan.Zero);

        power = 0m;
        return RemainingEnergy == 0m || offeredPower == 0m ? this : Draw(Math.Min(offeredPower, MaximumPower), duration, out power);
    }

    /// <summary>
    /// Lets the car draw a power for the duration, also more than its maximum, which is an average. In its last step it only draws the remaining energy.
    /// </summary>
    /// <param name="wantedPower">Power in W that the car draws as long as energy remains, from 0.</param>
    /// <param name="duration">The length of the step, above 0.</param>
    /// <param name="power">Average power in W that the car draws over the step.</param>
    /// <returns>The state after the step.</returns>
    internal VehicleModel Draw(decimal wantedPower, TimeSpan duration, out decimal power)
    {
        power = wantedPower;
        var energy = power * duration.Ticks / TimeSpan.TicksPerHour;
        if (energy > RemainingEnergy)
        {
            power = RemainingEnergy * TimeSpan.TicksPerHour / duration.Ticks;
            return this with { RemainingEnergy = 0m };
        }

        // A rounding error is no energy that the car still wants. It would charge for one more step.
        var remaining = RemainingEnergy - energy;
        return this with { RemainingEnergy = remaining < SmallestEnergy ? 0m : remaining };
    }
}
