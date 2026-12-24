using System.Text.Json.Serialization;

namespace Namotion.Devices.SunSpec.Blocks.Definitions;

/// <summary>
/// Options of one point of a block definition.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed class SunSpecBlockPointOptions
{
    /// <summary>Gets the smallest valid value, inclusive, in the point's unit after its fixed scale factor (0 to 100 for a "%" point); smaller values become null.</summary>
    [JsonPropertyName("minimum")]
    public decimal? Minimum { get; init; }

    /// <summary>Gets the largest valid value, inclusive, in the point's unit after its fixed scale factor; larger values become null.</summary>
    [JsonPropertyName("maximum")]
    public decimal? Maximum { get; init; }

    /// <summary>Gets whether an integer point is a cumulative counter for history, keeping its "not available" value.</summary>
    [JsonPropertyName("cumulative")]
    public bool IsCumulative { get; init; }
}
