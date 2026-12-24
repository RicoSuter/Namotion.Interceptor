namespace HomeBlaze.Energy.Results.Publishing;

/// <summary>
/// Explains in the status which recorded values the results are missing.
/// </summary>
internal static class MissingValuesMessage
{
    // A restart or a short outage is normal and changes the results little.
    private const decimal MaximumMissingShare = 0.05m;
    private const decimal MinimumNamedShare = 0.01m;

    /// <summary>
    /// Creates the message, or null when all values are there for at least 95 % of the simulated time.
    /// </summary>
    /// <param name="coveredShare">The share from 0 to 1 of the simulated time for which all values are there.</param>
    /// <param name="missing">The entry of the configuration, the path and the missing share from 0 to 1 of each value.</param>
    public static string? Create(decimal coveredShare, IEnumerable<(string Entry, string Path, decimal Share)> missing)
    {
        var values = missing.Where(value => value.Share >= MinimumNamedShare).OrderByDescending(value => value.Share).ToArray();
        if (1m - coveredShare <= MaximumMissingShare && values.All(value => value.Share <= MaximumMissingShare))
        {
            return null;
        }

        // Right after a gap, the power of a load cannot be told from the one of the house while it changes.
        if (values.Length == 0)
        {
            return $"The consumption without the cars is unknown for {GetPercent(1m - coveredShare)} of the simulated time, "
                + "because a car changed its power right after values were missing.";
        }

        var problem = coveredShare == 0m
            ? "No results, because not all values were ever recorded at the same time. Missing: "
            : "Recorded values are missing, so the results are less reliable: ";
        var names = values.Select(value => $"{value.Entry} ('{value.Path}') {GetPercent(value.Share)}");
        return $"{problem}{string.Join(", ", names)} of the simulated time. Check whether the devices are online and history records these values.";
    }

    private static string GetPercent(decimal share) => $"{decimal.Round(share * 100m)} %";
}
