namespace Namotion.Matter.Generator.Parsing.Raw.DataTypes;

internal sealed record RawEnum(string Name, string? Base, IReadOnlyList<RawEnumItem> Items) : RawDataType(Name);
