namespace Namotion.Matter.Generator.Parsing.RawDataTypes;

internal sealed record RawEnum(string Name, IReadOnlyList<RawEnumItem> Items) : RawDataType(Name);
