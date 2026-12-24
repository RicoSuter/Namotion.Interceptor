using HomeBlaze.Energy.Simulation.Recording.Sources;

namespace HomeBlaze.Energy.Simulation.Vehicles;

/// <summary>
/// A car whose charge level the simulation follows. Invalid values throw an <see cref="ArgumentOutOfRangeException"/>.
/// </summary>
/// <param name="Vehicle">Where its recorded values come from.</param>
/// <param name="Capacity">Usable energy in Wh of the full battery, above 0.</param>
/// <param name="Efficiency">Share of the energy from the charger that reaches the battery, above 0 and at most 1.</param>
/// <param name="MinimumLevel">Level from 0 to 1 below which the car charges at once at full power.</param>
internal sealed record SimulatedVehicle(RecordedVehicle Vehicle, decimal Capacity, decimal Efficiency, decimal MinimumLevel)
{
    /// <summary>
    /// Usable energy in Wh of the full battery.
    /// </summary>
    public decimal Capacity { get; } = Capacity > 0m
        ? Capacity
        : throw new ArgumentOutOfRangeException(nameof(Capacity), Capacity, "The capacity must be above 0.");

    /// <summary>
    /// Share of the energy from the charger that reaches the battery.
    /// </summary>
    public decimal Efficiency { get; } = Efficiency is > 0m and <= 1m
        ? Efficiency
        : throw new ArgumentOutOfRangeException(nameof(Efficiency), Efficiency, "The efficiency must be above 0 and at most 1.");

    /// <summary>
    /// Level from 0 to 1 below which the car charges at once at full power.
    /// </summary>
    public decimal MinimumLevel { get; } = MinimumLevel is >= 0m and <= 1m
        ? MinimumLevel
        : throw new ArgumentOutOfRangeException(nameof(MinimumLevel), MinimumLevel, "The level must be from 0 to 1.");
}
