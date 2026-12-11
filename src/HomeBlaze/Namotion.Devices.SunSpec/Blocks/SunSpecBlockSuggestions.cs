using Namotion.Devices.SunSpec.Blocks.Definitions;

namespace Namotion.Devices.SunSpec.Blocks;

/// <summary>
/// Matches the Common model of each unit against the block definitions. A suggestion is valid when accepted as it is:
/// its name is unique and it neither overlaps nor sits within the register gap of a configured block of the same unit.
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
            suggestions.AddRange(Create(unit.UnitId, unit.Manufacturer, unit.Model, configured, definitions, usedNames));
        }

        return [.. suggestions];
    }

    internal static SunSpecBlockSuggestion[] Create(
        int unitId, string? manufacturer, string? model, IReadOnlyList<SunSpecBlockConfiguration> configured,
        IReadOnlyDictionary<string, SunSpecBlockDefinition> definitions)
        => Create(unitId, manufacturer, model, configured, definitions, configured.Select(block => block.Name).ToHashSet(StringComparer.Ordinal));

    private static SunSpecBlockSuggestion[] Create(
        int unitId, string? manufacturer, string? model, IReadOnlyList<SunSpecBlockConfiguration> configured,
        IReadOnlyDictionary<string, SunSpecBlockDefinition> definitions, HashSet<string> usedNames)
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
                if (IsInConflict(address, definition.Length, unitId, configured, definitions))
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

                suggestions.Add(new SunSpecBlockSuggestion(name, definition.Name, address, unitId));
            }
        }

        return [.. suggestions];
    }

    // The same rule as the configuration validator: blocks of one unit within the register gap would be polled together.
    private static bool IsInConflict(
        int address, int length, int unitId, IReadOnlyList<SunSpecBlockConfiguration> configured, IReadOnlyDictionary<string, SunSpecBlockDefinition> definitions)
    {
        const int gap = SunSpecDevice.MaximumRegisterGap;
        var end = address + length;
        foreach (var block in configured)
        {
            if (block.UnitId != unitId)
            {
                continue;
            }

            var otherEnd = block.Address + (definitions.TryGetValue(block.Definition, out var other) ? other.Length : 0);
            if (address <= otherEnd + gap && block.Address <= end + gap)
            {
                return true;
            }
        }

        return false;
    }
}
