using System.Text.RegularExpressions;
using Namotion.Devices.SunSpec.Blocks.Definitions;
using Namotion.Devices.SunSpec.Discovery;

namespace Namotion.Devices.SunSpec.Blocks;

/// <summary>
/// Validates the configured blocks before a connection starts.
/// </summary>
internal static partial class SunSpecBlockConfigurationValidator
{
    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_]*\z")]
    private static partial Regex NamePattern();

    public static bool TryValidate(
        SunSpecBlockConfiguration[]? configured, byte[] unitIds, IReadOnlyDictionary<string, SunSpecBlockDefinition> definitions,
        out SunSpecBlockConfiguration[] blocks, out string? error)
    {
        blocks = [];
        error = null;
        if (configured is null || configured.Length == 0)
        {
            return true;
        }

        var result = new List<SunSpecBlockConfiguration>(configured.Length);
        var names = new HashSet<string>(StringComparer.Ordinal);
        var ranges = new List<ConfiguredRange>();
        for (var index = 0; index < configured.Length; index++)
        {
            if (configured[index] is not { } block)
            {
                error = $"Block entry {index + 1} is empty";
                return false;
            }

            if (!TryValidateBlock(block, unitIds, definitions, names, ranges, out var effective, out error))
            {
                return false;
            }

            result.Add(effective);
        }

        blocks = [.. result];
        return true;
    }

    private static bool TryValidateBlock(
        SunSpecBlockConfiguration block, byte[] unitIds, IReadOnlyDictionary<string, SunSpecBlockDefinition> definitions,
        HashSet<string> names, List<ConfiguredRange> ranges,
        out SunSpecBlockConfiguration effective, out string? error)
    {
        effective = block;
        var end = 0;
        error = GetNameError(block, names) ?? GetDefinitionError(block, definitions, out end);
        if (error is not null)
        {
            return false;
        }

        var unitId = block.UnitId ?? unitIds[0];
        error = GetUnitError(block, unitId, unitIds) ?? GetOverlapError(block, unitId, end, ranges);
        if (error is not null)
        {
            return false;
        }

        ranges.Add(new ConfiguredRange(unitId, block.Address, end, block.Name));
        effective = block with { UnitId = unitId };
        return true;
    }

    private static string? GetNameError(SunSpecBlockConfiguration block, HashSet<string> names)
    {
        if (string.IsNullOrEmpty(block.Name) || !NamePattern().IsMatch(block.Name))
        {
            return $"Block name '{block.Name}' must start with a letter and use letters, digits and underscores only";
        }

        return names.Add(block.Name) ? null : $"Block name {block.Name} is used twice";
    }

    private static string? GetDefinitionError(
        SunSpecBlockConfiguration block, IReadOnlyDictionary<string, SunSpecBlockDefinition> definitions, out int end)
    {
        end = 0;
        if (block.Definition is null || !definitions.TryGetValue(block.Definition, out var definition))
        {
            return $"Block {block.Name} uses the unknown definition {block.Definition}";
        }

        end = block.Address + definition.Length;
        return block.Address is < 0 or > 0xFFFF || end > SunSpecChainReader.AddressCount
            ? $"Block {block.Name} does not fit into the addresses 0 to 65535"
            : null;
    }

    private static string? GetUnitError(SunSpecBlockConfiguration block, int unitId, byte[] unitIds)
        => unitId is < 1 or > 247 || !unitIds.Contains((byte)unitId)
            ? $"Block {block.Name} uses unit ID {unitId}, which is not configured"
            : null;

    // The poller merges reads of one unit across gaps of up to MaximumRegisterGap registers, so blocks closer than
    // that would be polled with registers that neither probe read.
    private static string? GetOverlapError(
        SunSpecBlockConfiguration block, int unitId, int end, List<ConfiguredRange> ranges)
    {
        const int gap = SunSpecDevice.MaximumRegisterGap;
        foreach (var other in ranges)
        {
            if (other.UnitId == unitId && SunSpecBlockRanges.IsWithinGap(block.Address, end, other.Start, other.End, gap))
            {
                return block.Address < other.End && other.Start < end
                    ? $"Blocks {other.Name} and {block.Name} overlap"
                    : $"Blocks {other.Name} and {block.Name} must be more than {gap} registers apart";
            }
        }

        return null;
    }

    private readonly record struct ConfiguredRange(int UnitId, int Start, int End, string Name);
}
