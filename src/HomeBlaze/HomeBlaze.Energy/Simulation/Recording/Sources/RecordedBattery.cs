namespace HomeBlaze.Energy.Simulation.Recording.Sources;

/// <summary>
/// A recorded house battery. An invalid capacity throws an <see cref="ArgumentOutOfRangeException"/>.
/// </summary>
/// <param name="Name">The entry of the configuration that it comes from, for messages.</param>
/// <param name="PowerPath">Path of the recorded power in W in the history, positive when discharging.</param>
/// <param name="IsInverted">True when the recorded power is positive when charging.</param>
/// <param name="LevelPath">Path of the recorded level from 0 to 1 in the history.</param>
/// <param name="Capacity">Weight of the level when there are several batteries, above 0 and in the same unit for all of them.</param>
internal sealed record RecordedBattery(string Name, string PowerPath, bool IsInverted, string LevelPath, decimal Capacity)
{
    /// <summary>
    /// Weight of the level when there are several batteries.
    /// </summary>
    public decimal Capacity { get; } = Capacity > 0m
        ? Capacity
        : throw new ArgumentOutOfRangeException(nameof(Capacity), Capacity, "The capacity must be above 0.");
}
