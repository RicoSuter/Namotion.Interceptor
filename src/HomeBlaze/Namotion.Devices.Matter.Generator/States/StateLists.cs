using System.Text.Json;
using System.Text.Json.Serialization;

namespace Namotion.Devices.Matter.Generator.States;

/// <summary>
/// Which generated cluster attributes are state and with which flags, and the units of attributes and command fields,
/// loaded from <c>states.json</c>. Attribute entries are <c>Cluster.Attribute</c> with C# names.
/// </summary>
public sealed class StateLists
{
    /// <summary>Gets the clusters, with C# names, whose attributes are not state unless <see cref="IncludedAttributes"/> names them.</summary>
    [JsonPropertyName("excludedClusters")]
    public IReadOnlyList<string> ExcludedClusters { get; init; } = [];

    /// <summary>Gets the attributes of excluded clusters that are state.</summary>
    [JsonPropertyName("includedAttributes")]
    public IReadOnlyList<string> IncludedAttributes { get; init; } = [];

    /// <summary>Gets the attributes of other clusters that are not state.</summary>
    [JsonPropertyName("excludedAttributes")]
    public IReadOnlyList<string> ExcludedAttributes { get; init; } = [];

    /// <summary>Gets the state attributes that history does not record.</summary>
    [JsonPropertyName("notHistorized")]
    public IReadOnlyList<string> NotHistorized { get; init; } = [];

    /// <summary>Gets the numeric state attributes that are cumulative counters.</summary>
    [JsonPropertyName("cumulative")]
    public IReadOnlyList<string> Cumulative { get; init; } = [];

    /// <summary>Gets the unit of each semantic Matter type, such as <c>temperature</c>, keyed by its specification name.</summary>
    [JsonPropertyName("semanticUnits")]
    public IReadOnlyDictionary<string, UnitScale> SemanticUnits { get; init; } = new Dictionary<string, UnitScale>();

    /// <summary>
    /// Gets the unit of attributes (<c>Cluster.Attribute</c>) and command fields (<c>Cluster.Command.Field</c>), with C#
    /// names, whose unit only the specification text defines.
    /// </summary>
    [JsonPropertyName("scales")]
    public IReadOnlyDictionary<string, UnitScale> Scales { get; init; } = new Dictionary<string, UnitScale>();

    /// <summary>Loads the lists embedded in the generator.</summary>
    public static StateLists LoadBuiltIn()
    {
        using var stream = typeof(StateLists).Assembly.GetManifestResourceStream("Matter/states.json")
            ?? throw new InvalidOperationException("The embedded states.json is missing.");
        return JsonSerializer.Deserialize(stream, StateListsJsonContext.Default.StateLists)
               ?? throw new InvalidDataException("The state lists are empty.");
    }
}
