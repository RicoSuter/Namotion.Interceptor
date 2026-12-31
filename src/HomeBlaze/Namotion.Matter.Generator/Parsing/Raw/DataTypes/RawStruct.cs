namespace Namotion.Matter.Generator.Parsing.Raw.DataTypes;

internal sealed record RawStruct(string Name, bool IsFabricScoped, IReadOnlyList<RawField> Fields) : RawDataType(Name);
