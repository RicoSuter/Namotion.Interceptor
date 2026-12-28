using Namotion.Devices.SunSpec.Blocks.Definitions;

namespace Namotion.Devices.SunSpec.Blocks;

/// <summary>
/// Matches the Common model of each unit against the block definitions. A suggestion is valid when accepted as it is:
/// its name is unique and it neither overlaps nor sits within the register gap of the chain, a configured block or another
/// suggestion of the same unit.
/// </summary>
internal static class SunSpecBlockSuggestions
{
    /// <summary>
    /// Gets the suggestions for every unit from the Common model its chain starts with.
    /// </summary>
    public static SunSpecBlockSuggestion[] Get(
        IEnumerable<SunSpecUnit> units, IReadOnlyList<SunSpecBlockConfiguration> configured, IReadOnlyDictionary<string, SunSpecBlockDefinition> definitions)
    {
        var usedNames = configured.Select(block => block.Name).ToHashSet(StringComparer.Ordinal);
        var suggestions = new List<SunSpecBlockSuggestion>();
        foreach (var unit in units)
        {
            var taken = GetTakenRanges(unit.UnitId, configured, definitions);
            if (SunSpecBlockDiscovery.GetChainRange(unit) is { } chain && chain.End > chain.Start)
            {
                taken.Add(chain);
            }

            suggestions.AddRange(Create(unit.UnitId, unit.Manufacturer, unit.Model, definitions, taken, usedNames));
        }

        return [.. suggestions];
    }

    internal static SunSpecBlockSuggestion[] Create(
        int unitId, string? manufacturer, string? model, IReadOnlyList<SunSpecBlockConfiguration> configured,
        IReadOnlyDictionary<string, SunSpecBlockDefinition> definitions)
        => Create(unitId, manufacturer, model, definitions, GetTakenRanges(unitId, configured, definitions),
            configured.Select(block => block.Name).ToHashSet(StringComparer.Ordinal));

    // Each suggestion is added to the taken ranges, so suggestions accepted together are valid together too.
    private static SunSpecBlockSuggestion[] Create(
        int unitId, string? manufacturer, string? model, IReadOnlyDictionary<string, SunSpecBlockDefinition> definitions,
        List<(int Start, int End)> taken, HashSet<string> usedNames)
    {
        var suggestions = new List<SunSpecBlockSuggestion>();
        foreach (var definition in definitions.Values.OrderBy(definition => definition.Name, StringComparer.Ordinal))
        {
            if (definition.Match?.IsMatch(manufacturer, model) != true)
            {
                continue;
            }

            var baseName = new string((definition.Label ?? definition.Name).Where(char.IsAsciiLetterOrDigit).ToArray());
            if (baseName.Length == 0 || !char.IsAsciiLetter(baseName[0]))
            {
                baseName = "Block" + baseName;
            }

            for (var index = 0; index < definition.Addresses.Count; index++)
            {
                var address = definition.Addresses[index];
                var end = address + definition.Length;
                if (taken.Exists(range => SunSpecBlockRanges.IsWithinGap(address, end, range.Start, range.End, SunSpecDevice.MaximumRegisterGap)))
                {
                    continue;
                }

                var number = index + 1;
                var name = $"{baseName}{number}";
                while (!usedNames.Add(name))
                {
                    number++;
                    name = $"{baseName}{number}";
                }

                taken.Add((address, end));
                suggestions.Add(new SunSpecBlockSuggestion(name, definition.Name, address, unitId));
            }
        }

        return [.. suggestions];
    }

    private static List<(int Start, int End)> GetTakenRanges(
        int unitId, IReadOnlyList<SunSpecBlockConfiguration> configured, IReadOnlyDictionary<string, SunSpecBlockDefinition> definitions)
        => configured
            .Where(block => block.UnitId == unitId)
            .Select(block => (block.Address, block.Address + (definitions.TryGetValue(block.Definition, out var other) ? other.Length : 0)))
            .ToList();
}
