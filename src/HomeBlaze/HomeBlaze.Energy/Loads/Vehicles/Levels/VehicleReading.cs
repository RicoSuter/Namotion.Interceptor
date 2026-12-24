namespace HomeBlaze.Energy.Loads.Vehicles.Levels;

/// <summary>
/// A charge level that a car measured, with what it reported about its plug at the same time.
/// </summary>
/// <param name="Level">The measured level, from 0 to 1. Another value throws an <see cref="ArgumentOutOfRangeException"/>.</param>
/// <param name="MeasuredAt">When the car measured the level, which can be hours before it was received.</param>
/// <param name="IsPluggedIn">Whether the car was plugged in at that time, or null when it does not tell or the time of that report is not known.</param>
/// <param name="PlugChangedAt">Since when the car says the same about its plug, or null when that is not known.</param>
internal sealed record VehicleReading(decimal Level, DateTimeOffset MeasuredAt, bool? IsPluggedIn = null, DateTimeOffset? PlugChangedAt = null)
{
    /// <summary>The measured level, from 0 to 1.</summary>
    public decimal Level { get; } = Level is >= 0m and <= 1m
        ? Level
        : throw new ArgumentOutOfRangeException(nameof(Level), Level, "The level must be from 0 to 1.");
}
