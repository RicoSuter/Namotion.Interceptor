namespace HomeBlaze.Energy.Loads.Setpoints;

/// <summary>
/// A load whose power can be set in steps of a resolution between a minimum and a maximum.
/// The supported powers are the minimum, the minimum plus whole steps of the resolution, and the maximum, also when it lies between two steps.
/// </summary>
/// <param name="MinimumPower">The least a running load draws, in W, above 0.</param>
/// <param name="MaximumPower">The most a running load draws, in W, not below the minimum.</param>
/// <param name="Resolution">The size of one step, in W, above 0.</param>
/// <param name="Phases">The number of phases the load draws from, 1 or 3.</param>
internal sealed record ContinuousPowerModel(decimal MinimumPower, decimal MaximumPower, decimal Resolution, int Phases)
    : LoadPowerModel(Phases)
{
    /// <inheritdoc />
    public override decimal MinimumPower { get; } = MinimumPower > 0
        ? MinimumPower
        : throw new ArgumentOutOfRangeException(nameof(MinimumPower), MinimumPower, "The minimum power must be above 0.");

    /// <inheritdoc />
    public override decimal MaximumPower { get; } = MaximumPower >= MinimumPower
        ? MaximumPower
        : throw new ArgumentOutOfRangeException(nameof(MaximumPower), MaximumPower, "The maximum power must not be below the minimum power.");

    /// <summary>The size of one step, in W.</summary>
    public decimal Resolution { get; } = Resolution > 0
        ? Resolution
        : throw new ArgumentOutOfRangeException(nameof(Resolution), Resolution, "The resolution must be above 0.");

    /// <inheritdoc />
    public override decimal RoundDown(decimal power)
    {
        if (power <= MinimumPower)
        {
            return MinimumPower;
        }

        if (power >= MaximumPower)
        {
            return MaximumPower;
        }

        var step = GetNearestStep(power);
        var nearest = GetPower(step);
        return nearest <= power ? nearest : GetPower(step - 1);
    }

    /// <inheritdoc />
    public override decimal RoundUp(decimal power)
    {
        if (power <= MinimumPower)
        {
            return MinimumPower;
        }

        if (power >= MaximumPower)
        {
            return MaximumPower;
        }

        var step = GetNearestStep(power);
        var nearest = GetPower(step);
        return Math.Min(nearest >= power ? nearest : GetPower(step + 1), MaximumPower);
    }

    // Rounding to the nearest step and comparing the powers keeps a power of the model as it is, also when the resolution is no finite decimal.
    // Rounding the quotient up or down would then be off by a whole step.
    private decimal GetNearestStep(decimal power) => Math.Round((power - MinimumPower) / Resolution);

    private decimal GetPower(decimal step) => MinimumPower + step * Resolution;
}
