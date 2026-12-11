using System.Text.Json.Serialization;
using Namotion.Devices.SunSpec.Definitions;
using Namotion.Interceptor.Modbus;

namespace Namotion.Devices.SunSpec.Blocks.Definitions;

/// <summary>
/// A vendor block: SunSpec JSON points at a fixed address, without the model ID and length registers.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed class SunSpecBlockDefinition
{
    [JsonPropertyName("name")]
    public required string Name { get; init; }

    /// <summary>Gets the numeric model ID, which a block must not have; only read to reject it.</summary>
    [JsonPropertyName("id")]
    public int? Id { get; init; }

    [JsonPropertyName("label")]
    public string? Label { get; init; }

    [JsonPropertyName("wordOrder")]
    [JsonConverter(typeof(JsonStringEnumConverter<ModbusWordOrder>))]
    public ModbusWordOrder WordOrder { get; init; } = ModbusWordOrder.HighWordFirst;

    [JsonPropertyName("match")]
    public SunSpecBlockMatch? Match { get; init; }

    [JsonPropertyName("addresses")]
    public IReadOnlyList<int> Addresses { get; init => field = value ?? []; } = [];

    [JsonPropertyName("pointOptions")]
    public IReadOnlyDictionary<string, SunSpecBlockPointOptions> PointOptions
    {
        get;
        init => field = value ?? new Dictionary<string, SunSpecBlockPointOptions>(StringComparer.Ordinal);
    } = new Dictionary<string, SunSpecBlockPointOptions>(StringComparer.Ordinal);

    /// <summary>Gets the name of the point whose raw registers must not all be zero for the block's values to count, or <c>null</c> for none.</summary>
    [JsonPropertyName("guard")]
    public string? Guard { get; init; }

    [JsonPropertyName("group")]
    public required SunSpecGroupDefinition Group { get; init; }

    /// <summary>Gets the number of registers of the block, pads included.</summary>
    [JsonIgnore]
    public int Length => Group.Points.Sum(point => point.Size);
}
