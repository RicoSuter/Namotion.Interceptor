namespace Namotion.Matter.Generator.Parsing.Raw.DataTypes;

internal sealed record RawEnum(string Name, IReadOnlyList<RawEnumItem> Items) : RawDataType(Name);
