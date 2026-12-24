using HomeBlaze.Abstractions;

namespace HomeBlaze.Energy.Loads;

/// <summary>
/// The names under which the owner knows the loads of an energy manager.
/// </summary>
public static class LoadNames
{
    /// <summary>
    /// Gets the titles of the devices by the name of their load. A device that is missing, has no title or shares it with another one has the name of its load.
    /// </summary>
    public static IReadOnlyDictionary<string, string> Get(EnergyManager manager)
    {
        var titles = manager.Loads.ToDictionary(load => load.Key, load => (load.Value?.FindDevice() as ITitleProvider)?.Title, StringComparer.Ordinal);
        return titles.ToDictionary(
            entry => entry.Key,
            entry => !string.IsNullOrWhiteSpace(entry.Value) && titles.Values.Count(title => title == entry.Value) == 1 ? entry.Value : entry.Key,
            StringComparer.Ordinal);
    }
}
