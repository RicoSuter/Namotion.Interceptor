namespace Namotion.Matter.Generator.Model.Types;

/// <summary>A struct, or the payload record of a command or event.</summary>
public sealed record StructDefinition(string Name, string SpecificationName, StructKind Kind, IReadOnlyList<FieldDefinition> Fields)
    : DataTypeDefinition(Name, SpecificationName);
