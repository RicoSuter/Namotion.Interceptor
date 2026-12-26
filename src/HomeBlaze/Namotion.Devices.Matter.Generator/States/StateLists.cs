using System.Text.Json;
using System.Text.Json.Serialization;

namespace Namotion.Devices.Matter.Generator.States;

/// <summary>The units of the generated cluster attributes and command fields, loaded from <c>states.json</c>.</summary>
public sealed class StateLists
{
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
