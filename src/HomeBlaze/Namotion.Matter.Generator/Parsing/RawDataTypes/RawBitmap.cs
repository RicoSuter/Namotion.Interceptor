namespace Namotion.Matter.Generator.Parsing.RawDataTypes;

internal sealed record RawBitmap(string Name, string? Base, IReadOnlyList<RawBitfield> Bitfields) : RawDataType(Name);
