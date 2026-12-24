namespace Namotion.Devices.SunSpec.Discovery;

/// <summary>
/// The status message of the units of a connected <see cref="SunSpecDevice"/>.
/// </summary>
internal static class SunSpecDiscoveryStatus
{
    /// <summary>
    /// Gets the status message of a connected device: which configured units were not found and why, for those without
    /// a "SunS" marker (see <see cref="SunSpecMarkerSearchResult.MissingCause"/>), or <c>null</c> when all were found.
    /// </summary>
    public static string? GetStatusMessage(IReadOnlyList<byte> unitIds, Dictionary<int, SunSpecUnit> units, IReadOnlyDictionary<byte, string> missingMarkerCauses)
    {
        var missingUnitIds = unitIds.Where(unitId => !units.ContainsKey(unitId)).ToArray();
        var message = units.Count == 0 ? "No SunSpec unit found" : missingUnitIds.Length switch
        {
            0 => null,
            1 => $"Unit {missingUnitIds[0]} not found",
            _ => $"Units {string.Join(", ", missingUnitIds)} not found"
        };

        if (message is null || missingMarkerCauses.Count == 0)
        {
            return message;
        }

        var causes = missingUnitIds
            .Where(missingMarkerCauses.ContainsKey)
            .GroupBy(unitId => missingMarkerCauses[unitId])
            .ToArray();

        if (causes.Length == 1 && missingMarkerCauses.Count == missingUnitIds.Length)
        {
            return $"{message}: {causes[0].Key}";
        }

        return $"{message}: " + string.Join("; ", causes.Select(cause => cause.Count() == 1
            ? $"{cause.Key} for unit {cause.First()}"
            : $"{cause.Key} for units {string.Join(", ", cause)}"));
    }
}
