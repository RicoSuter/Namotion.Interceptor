using Namotion.Matter.Generator.Model.Types;

namespace Namotion.Matter.Generator.Model;

/// <summary>An attribute.</summary>
public sealed record AttributeDefinition(
    uint Id,
    string Name,
    string SpecificationName,
    TypeReference Type,
    bool IsNullable,
    bool IsWritable,
    Conformance Conformance);
