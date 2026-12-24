namespace HomeBlaze.Energy.Simulation.House;

/// <summary>
/// The properties of a simulated house battery. Invalid values throw an <see cref="ArgumentOutOfRangeException"/>.
/// </summary>
/// <param name="Capacity">Usable energy in Wh when full, above 0.</param>
/// <param name="ReserveLevel">Level from 0 to 1 below which the battery does not discharge.</param>
/// <param name="MaximumChargePower">Maximum power in W from the house into the battery, from 0.</param>
/// <param name="MaximumDischargePower">Maximum power in W from the battery into the house, from 0.</param>
/// <param name="RoundTripEfficiency">Share from 0 (exclusive) to 1 of the charged energy that comes out again.</param>
public sealed record BatteryOptions(
    decimal Capacity,
    decimal ReserveLevel,
    decimal MaximumChargePower,
    decimal MaximumDischargePower,
    decimal RoundTripEfficiency)
{
    /// <summary>
    /// Energy in Wh that fits into the battery when full.
    /// </summary>
    public decimal Capacity { get; } = Capacity > 0m
        ? Capacity
        : throw new ArgumentOutOfRangeException(nameof(Capacity), Capacity, "The capacity must be above 0.");

    /// <summary>
    /// Level from 0 to 1 below which the battery does not discharge.
    /// </summary>
    public decimal ReserveLevel { get; } = ReserveLevel is >= 0m and <= 1m
        ? ReserveLevel
        : throw new ArgumentOutOfRangeException(nameof(ReserveLevel), ReserveLevel, "The level must be from 0 to 1.");

    /// <summary>
    /// Maximum power in W from the house into the battery.
    /// </summary>
    public decimal MaximumChargePower { get; } = MaximumChargePower >= 0m
        ? MaximumChargePower
        : throw new ArgumentOutOfRangeException(nameof(MaximumChargePower), MaximumChargePower, "The power must not be below 0.");

    /// <summary>
    /// Maximum power in W from the battery into the house.
    /// </summary>
    public decimal MaximumDischargePower { get; } = MaximumDischargePower >= 0m
        ? MaximumDischargePower
        : throw new ArgumentOutOfRangeException(nameof(MaximumDischargePower), MaximumDischargePower, "The power must not be below 0.");

    /// <summary>
    /// Share from 0 (exclusive) to 1 of the charged energy that comes out again.
    /// </summary>
    public decimal RoundTripEfficiency { get; } = RoundTripEfficiency is > 0m and <= 1m
        ? RoundTripEfficiency
        : throw new ArgumentOutOfRangeException(nameof(RoundTripEfficiency), RoundTripEfficiency, "The efficiency must be above 0 and at most 1.");

    /// <summary>
    /// Efficiency of one direction, the square root of <see cref="RoundTripEfficiency"/>. Calculated once because a step uses it.
    /// </summary>
    internal decimal OneWayEfficiency { get; } = (decimal)Math.Sqrt((double)RoundTripEfficiency);
}
