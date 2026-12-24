using System.Runtime.CompilerServices;
using HomeBlaze.Energy.Configuration;

namespace HomeBlaze.Energy.Allocation.Inputs;

/// <summary>
/// Settings that decide how fast a load with <see cref="LoadInput.FollowsSurplus"/> reacts to the surplus.
/// Every duration must be from zero to one day, another value throws an <see cref="ArgumentOutOfRangeException"/>.
/// </summary>
internal sealed record LoadOptions
{
    /// <summary>
    /// How long the surplus must cover the minimum power, and the circuits must have room for it, without interruption before the load starts.
    /// </summary>
    public TimeSpan StartDelay { get; init => field = ValidateDuration(value); } = TimingConfiguration.DefaultStartDelay;

    /// <summary>
    /// How long the minimum power must be uncovered without interruption before the load stops. Also how long the load must draw less than its
    /// setpoint before it counts with its <see cref="LoadState.MeasuredDraw"/>.
    /// </summary>
    public TimeSpan StopDelay { get; init => field = ValidateDuration(value); } = TimingConfiguration.DefaultStopDelay;

    /// <summary>How long the load runs at least after it was switched on.</summary>
    public TimeSpan MinimumOnTime { get; init => field = ValidateDuration(value); } = TimingConfiguration.DefaultMinimumOnTime;

    /// <summary>
    /// How long the load stays off at least after it was switched off. Also applies in another mode than Optimize when a circuit switched it off.
    /// </summary>
    public TimeSpan MinimumOffTime { get; init => field = ValidateDuration(value); } = TimingConfiguration.DefaultMinimumOffTime;

    /// <summary>
    /// How long the load keeps its power at least before it changes again. A reduction for a circuit does not wait for it. Loads without
    /// <see cref="LoadInput.FollowsSurplus"/> follow the room in their circuits at once, in both directions.
    /// </summary>
    public TimeSpan ChangeInterval { get; init => field = ValidateDuration(value); } = TimingConfiguration.DefaultChangeInterval;

    /// <summary>
    /// The smallest change of power that is applied, in W, above 0. It does not hold back a change to or from the maximum power,
    /// nor a reduction to the minimum power because the surplus no longer covers more than the minimum powers.
    /// It also decides from which draw on the load counts with its <see cref="LoadState.MeasuredDraw"/>: when it draws at least this much less
    /// than its setpoint. A load that draws less than the threshold itself is full and only gets its minimum power. For both the threshold
    /// counts with at most half of the minimum power of the load, so a load at its minimum can still show that it wants more.
    /// </summary>
    public required decimal ChangeThreshold
    {
        get;
        init => field = value > 0
            ? value
            : throw new ArgumentOutOfRangeException(nameof(ChangeThreshold), value, "The change threshold must be above 0.");
    }

    /// <summary>What the load does while nothing covers its minimum power.</summary>
    public WhenNoSurplus WhenNoSurplus { get; init; }

    private static TimeSpan ValidateDuration(TimeSpan value, [CallerMemberName] string propertyName = "") =>
        value >= TimeSpan.Zero && value <= TimingConfiguration.MaximumDuration
            ? value
            : throw new ArgumentOutOfRangeException(propertyName, value, "The duration must be from zero to one day.");
}
