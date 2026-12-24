using System.Collections.Immutable;
using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Surplus;

namespace HomeBlaze.Energy.Control.Setup;

/// <summary>
/// The valid configuration of a manager that controls its loads.
/// </summary>
/// <param name="Site">How the surplus is calculated.</param>
/// <param name="Circuits">The circuits.</param>
/// <param name="GridMeters">The canonical paths of the grid meters, or the configured ones of those that were not found.</param>
/// <param name="Loads">The loads whose device was found.</param>
/// <param name="MissingLoads">The names of the other ones.</param>
internal sealed record ControlSetup(
    SiteOptions Site,
    ImmutableArray<CircuitInput> Circuits,
    ImmutableArray<string> GridMeters,
    ImmutableArray<ControlLoadSetup> Loads,
    ImmutableArray<string> MissingLoads)
{
    /// <summary>
    /// The devices and meters that only one manager can have.
    /// </summary>
    public IReadOnlyCollection<string> GetOwnedPaths() => [.. GridMeters, .. Loads.Select(load => load.DevicePath)];
}
