using HomeBlaze.Abstractions.Attributes;

namespace HomeBlaze.Energy.Loads;

/// <summary>
/// The car that the owner has picked at a charger with several cars. It holds until the car that was plugged in then, or the next one when none was,
/// is unplugged.
/// </summary>
public sealed record VehicleSelection
{
    /// <summary>
    /// The name of the car in <see cref="ChargerLoad.Vehicles"/>, or null for a guest.
    /// </summary>
    [Configuration]
    public string? Name { get; init; }

    /// <summary>
    /// When it was picked.
    /// </summary>
    [Configuration]
    public DateTimeOffset SelectedAt { get; init; }
}
