using System.Text.Json;
using System.Text.Json.Serialization;

namespace Namotion.Matter.Generator;

/// <summary>
/// Generation choices that are not part of the data model: C# identifier fixes, type corrections and the fields that hold
/// local time. All are keyed by paths of model names: <c>Cluster.Element</c> or <c>Cluster.Element.Member</c>, where
/// <c>Cluster</c> is the generated class name and the other parts are the names as the matter.js model spells them. An
/// entry that matches no element fails generation.
/// </summary>
public sealed class GeneratorOverrides
{
    /// <summary>Gets C# identifiers that replace the naming rule, keyed by element path.</summary>
    [JsonPropertyName("identifiers")]
    public IReadOnlyDictionary<string, string> Identifiers { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// Gets the paths of the <c>epoch-s</c> and <c>epoch-us</c> attributes and fields that the specification defines as
    /// local wall-clock time rather than UTC, which the model does not mark.
    /// </summary>
    [JsonPropertyName("localTimes")]
    public IReadOnlyList<string> LocalTimes { get; init; } = [];

    /// <summary>
    /// Gets the types that replace the model's type of an attribute or field whose specification text defines a more
    /// specific type, such as a count of seconds as a duration, keyed by path.
    /// </summary>
    [JsonPropertyName("types")]
    public IReadOnlyDictionary<string, TypeOverride> Types { get; init; } = new Dictionary<string, TypeOverride>();

    /// <summary>Loads the overrides embedded in the generator.</summary>
    public static GeneratorOverrides LoadBuiltIn()
    {
        using var stream = typeof(GeneratorOverrides).Assembly.GetManifestResourceStream("DataModel/overrides.json")
            ?? throw new InvalidOperationException("The embedded overrides.json is missing.");
        return Parse(stream);
    }

    /// <summary>Parses overrides from JSON, which may contain comments and trailing commas.</summary>
    /// <exception cref="InvalidDataException">The JSON is invalid or empty, or repeats a property or key.</exception>
    public static GeneratorOverrides Parse(Stream json)
    {
        try
        {
            return JsonSerializer.Deserialize(json, GeneratorOverridesJsonContext.Default.GeneratorOverrides)
                ?? throw new InvalidDataException("The overrides are empty.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"overrides.json is invalid: {exception.Message}", exception);
        }
    }
}
