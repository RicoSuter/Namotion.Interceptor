using System.Text.Json;
using System.Text.Json.Serialization;

namespace Namotion.Matter.Generator;

/// <summary>
/// Generation choices that are not part of the data model: excluded clusters, shared command payloads and naming fixes.
/// Keys of <see cref="SharedCommandPayloads"/>, <see cref="WireNames"/> and <see cref="Identifiers"/> are paths of
/// model names: <c>Cluster.Element</c> or <c>Cluster.Element.Member</c>, where <c>Cluster</c> is the generated class name
/// and the other parts are the names as the matter.js model spells them.
/// </summary>
public sealed class GeneratorOverrides
{
    /// <summary>Gets the class names of the clusters that are not generated.</summary>
    [JsonPropertyName("excludedClusters")]
    public IReadOnlyList<string> ExcludedClusters { get; init; } = [];

    /// <summary>Gets the commands whose fields are those of another command of the same cluster, keyed by command path.</summary>
    [JsonPropertyName("sharedCommandPayloads")]
    public IReadOnlyDictionary<string, string> SharedCommandPayloads { get; init; } = new Dictionary<string, string>();

    /// <summary>Gets wire names that replace the naming rule, keyed by element path.</summary>
    [JsonPropertyName("wireNames")]
    public IReadOnlyDictionary<string, string> WireNames { get; init; } = new Dictionary<string, string>();

    /// <summary>Gets C# identifiers that replace the naming rule, keyed by element path.</summary>
    [JsonPropertyName("identifiers")]
    public IReadOnlyDictionary<string, string> Identifiers { get; init; } = new Dictionary<string, string>();

    /// <summary>Loads the overrides embedded in the generator.</summary>
    public static GeneratorOverrides LoadBuiltIn()
    {
        using var stream = typeof(GeneratorOverrides).Assembly.GetManifestResourceStream("DataModel/overrides.json")
            ?? throw new InvalidOperationException("The embedded overrides.json is missing.");
        return Parse(stream);
    }

    /// <summary>Parses overrides from JSON, which may contain comments and trailing commas.</summary>
    public static GeneratorOverrides Parse(Stream json)
        => JsonSerializer.Deserialize(json, GeneratorOverridesJsonContext.Default.GeneratorOverrides)
           ?? throw new InvalidDataException("The overrides are empty.");
}

[JsonSourceGenerationOptions(AllowTrailingCommas = true, ReadCommentHandling = JsonCommentHandling.Skip)]
[JsonSerializable(typeof(GeneratorOverrides))]
internal sealed partial class GeneratorOverridesJsonContext : JsonSerializerContext;
