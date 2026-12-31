using Namotion.Matter.Generator.Model.Types;

namespace Namotion.Matter.Generator.Model;

/// <summary>A field of a struct, command or event.</summary>
/// <param name="Id">The field tag.</param>
/// <param name="Name">The C# property name.</param>
/// <param name="SpecificationName">The specification name.</param>
/// <param name="WireName">The field name matterjs-server uses.</param>
/// <param name="Type">The type.</param>
/// <param name="IsNullable">Whether the value can be null.</param>
/// <param name="IsOptional">Whether the field can be absent: any conformance other than mandatory without condition.</param>
/// <param name="Conformance">The conformance.</param>
public sealed record FieldDefinition(
    uint Id,
    string Name,
    string SpecificationName,
    string WireName,
    TypeReference Type,
    bool IsNullable,
    bool IsOptional,
    Conformance Conformance);
