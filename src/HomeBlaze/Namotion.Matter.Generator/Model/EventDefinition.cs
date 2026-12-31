using Namotion.Matter.Generator.Model.Types;

namespace Namotion.Matter.Generator.Model;

/// <summary>An event.</summary>
/// <param name="Id">The event ID.</param>
/// <param name="Name">The C# name.</param>
/// <param name="SpecificationName">The specification name.</param>
/// <param name="WireName">The event name matterjs-server uses.</param>
/// <param name="Priority">The priority: <c>debug</c>, <c>info</c> or <c>critical</c>.</param>
/// <param name="Fields">The fields.</param>
/// <param name="Payload">The payload record, or null for an event without fields.</param>
/// <param name="Conformance">The conformance.</param>
public sealed record EventDefinition(
    uint Id,
    string Name,
    string SpecificationName,
    string WireName,
    string Priority,
    IReadOnlyList<FieldDefinition> Fields,
    TypeReference? Payload,
    Conformance Conformance);
