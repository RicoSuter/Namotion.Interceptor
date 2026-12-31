namespace Namotion.Matter.Generator.Model.Types;

/// <summary>A bit, or a range of bits from <see cref="FromBit"/> to <see cref="ToBit"/>, of a bitmap.</summary>
public sealed record BitfieldDefinition(int FromBit, int ToBit, string Name, string SpecificationName);
