using System.Runtime.CompilerServices;
using HomeBlaze.Energy.Allocation.Inputs;

namespace HomeBlaze.Energy.Surplus;

/// <summary>
/// Settings that decide how the house battery and the residual grid power affect the surplus.
/// A level outside 0 to 1 and a power below 0 throw an <see cref="ArgumentOutOfRangeException"/>.
/// </summary>
internal sealed record SiteOptions
{
    /// <summary>
    /// Battery level from 0 to 1 below which the battery charges before loads get surplus.
    /// </summary>
    public decimal PriorityLevel { get; init => field = ValidateLevel(value); } = 0.4m;

    /// <summary>
    /// Battery level from 0 to 1 at or above which running loads may use the battery. 1 turns the buffer off.
    /// </summary>
    public decimal BufferLevel { get; init => field = ValidateLevel(value); } = 1m;

    /// <summary>
    /// Battery level from 0 to 1 at or above which loads may start from the battery. 1 turns it off.
    /// </summary>
    public decimal BufferStartLevel { get; init => field = ValidateLevel(value); } = 1m;

    /// <summary>
    /// Power in W that is kept back from the surplus, from 0. A negative value would invent surplus and draw it from the grid all the time. What
    /// a load may draw from the grid is its <see cref="LoadInput.Allowance"/>.
    /// </summary>
    public decimal ResidualPower { get; init => field = ValidatePower(value); } = 100m;

    /// <summary>
    /// Maximum charge power of the battery in W, or null when unknown. When set, the part of it that the
    /// battery does not currently draw is reserved while the battery is below the priority level.
    /// </summary>
    public decimal? MaximumBatteryChargePower
    {
        get;
        init => field = value is { } power ? ValidatePower(power) : null;
    }

    private static decimal ValidateLevel(decimal value, [CallerMemberName] string propertyName = "") =>
        value is >= 0m and <= 1m
            ? value
            : throw new ArgumentOutOfRangeException(propertyName, value, "The level must be from 0 to 1.");

    private static decimal ValidatePower(decimal value, [CallerMemberName] string propertyName = "") =>
        value >= 0m ? value : throw new ArgumentOutOfRangeException(propertyName, value, "The power must not be below 0.");
}
