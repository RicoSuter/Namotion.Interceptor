namespace Namotion.Matter.Generator.Model.Types;

/// <summary>A bitmap, generated as a <c>[Flags]</c> enum of <see cref="Underlying"/>.</summary>
public sealed record BitmapDefinition(string Name, string SpecificationName, PrimitiveType Underlying, IReadOnlyList<BitfieldDefinition> Bitfields)
    : DataTypeDefinition(Name, SpecificationName);
