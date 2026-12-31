using Namotion.Matter.Generator.Model.Types;

namespace Namotion.Matter.Generator.Model;

/// <summary>A command sent to a node (<see cref="IsRequest"/>) or a response or other command a node sends.</summary>
/// <param name="Id">The command ID.</param>
/// <param name="Name">The C# name.</param>
/// <param name="SpecificationName">The specification name.</param>
/// <param name="WireName">The command name matterjs-server takes.</param>
/// <param name="IsRequest">Whether a client sends the command to a node.</param>
/// <param name="ResponseName">The C# name of the response command, or null when the node answers with a status only.</param>
/// <param name="IsTimed">Whether the command requires a timed invoke.</param>
/// <param name="Fields">The fields.</param>
/// <param name="Payload">The payload record, or null for a command without fields.</param>
/// <param name="Conformance">The conformance.</param>
public sealed record CommandDefinition(
    uint Id,
    string Name,
    string SpecificationName,
    string WireName,
    bool IsRequest,
    string? ResponseName,
    bool IsTimed,
    IReadOnlyList<FieldDefinition> Fields,
    TypeReference? Payload,
    Conformance Conformance);
