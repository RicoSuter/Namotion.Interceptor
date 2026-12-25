using System.Text.Json;
using System.Text.Json.Serialization;

namespace Namotion.Devices.Matter.Generator;

/// <summary>
/// Which generated cluster commands get no <c>[Operation]</c>, which require confirmation, and which bitmap fields may be
/// left empty. Every timed command (<see cref="Namotion.Matter.Generator.Model.CommandDefinition.IsTimed"/>) that gets an
/// <c>[Operation]</c> requires confirmation unless <see cref="UnconfirmedTimedCommands"/> names it.
/// </summary>
public sealed class OperationLists
{
    /// <summary>Gets the clusters (<c>Cluster</c>) and commands (<c>Cluster.Command</c>), with C# names, that get no <c>[Operation]</c>.</summary>
    [JsonPropertyName("denied")]
    public IReadOnlyList<string> Denied { get; init; } = [];

    /// <summary>Gets the commands that are not timed, as <c>Cluster.Command</c> with C# names, whose <c>[Operation]</c> requires confirmation.</summary>
    [JsonPropertyName("confirmedCommands")]
    public IReadOnlyList<string> ConfirmedCommands { get; init; } = [];

    /// <summary>Gets the timed commands, as <c>Cluster.Command</c> with C# names, whose <c>[Operation]</c> requires no confirmation.</summary>
    [JsonPropertyName("unconfirmedTimedCommands")]
    public IReadOnlyList<string> UnconfirmedTimedCommands { get; init; } = [];

    /// <summary>
    /// Gets the fields, with C# names, that are optional and nullable and whose null parameter is sent as null instead of
    /// leaving the field out, because the specification gives the null a meaning of its own: a bare field name matches
    /// the field of that name in every command, <c>Cluster.Command.Field</c> one field.
    /// </summary>
    [JsonPropertyName("nullSentAsNull")]
    public IReadOnlyList<string> NullSentAsNull { get; init; } = [];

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
