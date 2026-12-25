namespace Namotion.Matter.Generator.Model.Types;

/// <summary>An enum.</summary>
public sealed record EnumDefinition(string Name, string SpecificationName, IReadOnlyList<EnumItemDefinition> Items)
    : DataTypeDefinition(Name, SpecificationName);
