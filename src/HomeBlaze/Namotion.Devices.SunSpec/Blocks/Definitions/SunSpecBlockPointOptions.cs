using System.Text.Json.Serialization;

namespace Namotion.Devices.SunSpec.Blocks.Definitions;

/// <summary>
/// Options of one point of a block definition.
/// </summary>
internal sealed class SunSpecBlockPointOptions
{
    /// <summary>Gets the smallest valid raw value (before scaling and unit conversion); smaller values become null.</summary>
    [JsonPropertyName("minimum")]
    public decimal? Minimum { get; init; }

    /// <summary>Gets the largest valid raw value (before scaling and unit conversion); larger values become null.</summary>
    [JsonPropertyName("maximum")]
    public decimal? Maximum { get; init; }

    /// <summary>Gets whether an integer point is a cumulative counter for history, keeping its "not available" value.</summary>
    [JsonPropertyName("cumulative")]
    public bool IsCumulative { get; init; }
}
