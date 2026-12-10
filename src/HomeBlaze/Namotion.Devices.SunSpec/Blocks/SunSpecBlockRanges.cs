using Namotion.Devices.SunSpec.Blocks.Definitions;
using Namotion.Devices.SunSpec.Definitions;

namespace Namotion.Devices.SunSpec.Blocks;

/// <summary>
/// Computes the registers a block is read in: the registers of its points, gaps of at most a few registers bridged,
/// at most <see cref="MaximumRegistersPerRead"/> per request. Pads larger than the gap are never read.
/// </summary>
internal static class SunSpecBlockRanges
{
    /// <summary>The Modbus limit of registers per read request.</summary>
    public const int MaximumRegistersPerRead = 125;

    public static IReadOnlyList<(int Offset, int Count)> GetReadRanges(SunSpecBlockDefinition definition, int maximumGap)
    {
        var merged = new List<(int Start, int End)>();
        foreach (var point in SunSpecPointMapping.GetPropertyPoints(definition.Group, isTopLevel: false).OrderBy(point => point.Offset))
        {
            var start = point.Offset;
            var end = point.Offset + point.Point.Size;
            if (merged.Count > 0 && start - merged[^1].End <= maximumGap)
            {
                merged[^1] = (merged[^1].Start, Math.Max(merged[^1].End, end));
            }
            else
            {
                merged.Add((start, end));
            }
        }

        var ranges = new List<(int Offset, int Count)>();
        foreach (var (start, end) in merged)
        {
            for (var offset = start; offset < end; offset += MaximumRegistersPerRead)
            {
                ranges.Add((offset, Math.Min(MaximumRegistersPerRead, end - offset)));
            }
        }

        return ranges;
    }
}
