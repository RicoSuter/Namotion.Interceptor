using System.Text.Json;
using System.Text.Json.Serialization;

namespace Namotion.Devices.Matter.Generator;

/// <summary>Which generated cluster commands get no <c>[Operation]</c>, which require confirmation, and which bitmap fields may be left empty.</summary>
public sealed class OperationLists
{
    /// <summary>Gets the clusters (<c>Cluster</c>) and commands (<c>Cluster.Command</c>), with C# names, that get no <c>[Operation]</c>.</summary>
    [JsonPropertyName("denied")]
    public IReadOnlyList<string> Denied { get; init; } = [];

    /// <summary>Gets the commands, as <c>Cluster.Command</c> with C# names, whose <c>[Operation]</c> requires confirmation.</summary>
    [JsonPropertyName("confirmedCommands")]
    public IReadOnlyList<string> ConfirmedCommands { get; init; } = [];

    /// <summary>
    /// Gets the bitmap fields, with C# names, whose operation parameter may be left empty, which sends no flags: a bare
    /// field name matches the field of that name in every command, <c>Cluster.Command.Field</c> one field.
    /// </summary>
    [JsonPropertyName("optionalBitmaps")]
    public IReadOnlyList<string> OptionalBitmaps { get; init; } = [];

    /// <summary>Loads the lists embedded in the generator.</summary>
    public static OperationLists LoadBuiltIn()
    {
        using var stream = typeof(OperationLists).Assembly.GetManifestResourceStream("Matter/operations.json")
            ?? throw new InvalidOperationException("The embedded operations.json is missing.");
        return JsonSerializer.Deserialize(stream, OperationListsJsonContext.Default.OperationLists)
               ?? throw new InvalidDataException("The operation lists are empty.");
    }
}

[JsonSourceGenerationOptions(AllowTrailingCommas = true, ReadCommentHandling = JsonCommentHandling.Skip)]
[JsonSerializable(typeof(OperationLists))]
internal sealed partial class OperationListsJsonContext : JsonSerializerContext;
