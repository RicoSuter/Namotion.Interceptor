using System.Text.Json;
using HomeBlaze.History.Abstractions;

namespace HomeBlaze.Energy.Simulation.Recording.Steps;

/// <summary>
/// Reads recorded values that are no numbers.
/// </summary>
internal static class HistoryPointExtensions
{
    /// <summary>
    /// Gets the value of an enum, which is recorded by its name, or null without one that is known.
    /// </summary>
    public static T? GetEnum<T>(this HistoryPoint point)
        where T : struct, Enum =>
        point.Json is { ValueKind: JsonValueKind.String } name && Enum.TryParse<T>(name.GetString(), out var value) && Enum.IsDefined(value) ? value : null;
}
