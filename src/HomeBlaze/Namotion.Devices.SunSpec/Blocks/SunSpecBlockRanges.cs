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
        var ranges = new List<(int Offset, int Count)>();
        var start = 0;
        var end = 0;
        var hasRange = false;
        foreach (var point in SunSpecPointMapping.GetPropertyPoints(definition.Group, isTopLevel: false).OrderBy(point => point.Offset))
        {
            var pointStart = point.Offset;
            var pointEnd = point.Offset + point.Point.Size;
            if (hasRange && pointStart - end <= maximumGap && Math.Max(end, pointEnd) - start <= MaximumRegistersPerRead)
            {
                end = Math.Max(end, pointEnd);
                continue;
            }

            if (hasRange)
            {
                AddChunks(ranges, start, end);
            }

            start = pointStart;
            end = pointEnd;
            hasRange = true;
        }

        if (hasRange)
        {
            AddChunks(ranges, start, end);
        }

        return ranges;
    }

    // Only a single point longer than one request is cut; ranges of several points never are, so no request starts inside a point.
    private static void AddChunks(List<(int Offset, int Count)> ranges, int start, int end)
    {
        for (var offset = start; offset < end; offset += MaximumRegistersPerRead)
        {
            ranges.Add((offset, Math.Min(MaximumRegistersPerRead, end - offset)));
        }
    }
}
