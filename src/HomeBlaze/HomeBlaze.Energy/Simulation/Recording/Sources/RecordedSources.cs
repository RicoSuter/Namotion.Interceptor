using System.Collections.Immutable;

namespace HomeBlaze.Energy.Simulation.Recording.Sources;

/// <summary>
/// Where the recorded values of a house are in the history. Without a grid meter, with two chargers of the same identifier or with a
/// list that is not initialized, an <see cref="ArgumentException"/> is thrown.
/// </summary>
/// <param name="Grid">The grid meters, which are summed, positive when importing. At least one.</param>
/// <param name="Production">The production meters, which are summed, positive when producing. Empty for a house without PV.</param>
/// <param name="ProductionIncludesBattery">True when the production meters also measure what the batteries discharge and charge.</param>
/// <param name="Batteries">The house batteries, which are summed.</param>
/// <param name="Chargers">The chargers whose power is not part of the base load.</param>
internal sealed record RecordedSources(
    ImmutableArray<RecordedPower> Grid,
    ImmutableArray<RecordedPower> Production,
    bool ProductionIncludesBattery,
    ImmutableArray<RecordedBattery> Batteries,
    ImmutableArray<RecordedCharger> Chargers)
{
    /// <summary>
    /// The grid meters, which are summed, positive when importing.
    /// </summary>
    public ImmutableArray<RecordedPower> Grid { get; } = !Grid.IsDefaultOrEmpty
        ? Grid
        : throw new ArgumentException("At least one grid meter is required.", nameof(Grid));

    /// <summary>
    /// The production meters, which are summed, positive when producing.
    /// </summary>
    public ImmutableArray<RecordedPower> Production { get; } = !Production.IsDefault
        ? Production
        : throw new ArgumentException("The production meters are not initialized.", nameof(Production));

    /// <summary>
    /// The house batteries, which are summed.
    /// </summary>
    public ImmutableArray<RecordedBattery> Batteries { get; } = !Batteries.IsDefault
        ? Batteries
        : throw new ArgumentException("The batteries are not initialized.", nameof(Batteries));

    /// <summary>
    /// The chargers whose power is not part of the base load.
    /// </summary>
    public ImmutableArray<RecordedCharger> Chargers { get; } =
        !Chargers.IsDefault && Chargers.DistinctBy(charger => charger.Id, StringComparer.Ordinal).Count() == Chargers.Length
            ? Chargers
            : throw new ArgumentException("The chargers are not initialized or two of them have the same identifier.", nameof(Chargers));

    /// <summary>
    /// The cars of all chargers whose charge level is used, empty by default.
    /// </summary>
    public ImmutableArray<RecordedVehicle> Vehicles { get; init; } = [];

    /// <summary>
    /// Path in the history that says whether the energy manager controlled the loads, or null when this is not used.
    /// </summary>
    public string? IsControllingPath { get; init; }

    /// <summary>
    /// What other energy managers have done with the chargers, empty by default. Several can have the same charger, but only one steers it at a time.
    /// </summary>
    public ImmutableArray<RecordedSteering> OtherManagers { get; init; } = [];
}
