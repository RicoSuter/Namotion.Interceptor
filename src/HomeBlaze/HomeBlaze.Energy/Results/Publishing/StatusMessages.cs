using System.Globalization;

namespace HomeBlaze.Energy.Results.Publishing;

/// <summary>
/// What the status says while there are no results and nothing is wrong.
/// </summary>
internal static class StatusMessages
{
    /// <summary>
    /// The devices are there, but history has no values of them yet.
    /// </summary>
    public const string WaitingForValues = "Waiting for recorded values.";

    /// <summary>
    /// Gets the message for a simulation that starts later.
    /// </summary>
    public static string GetLaterStart(DateOnly start) =>
        string.Create(CultureInfo.InvariantCulture, $"No results yet. The simulation starts on {start:ddd d MMM yyyy}.");
}
