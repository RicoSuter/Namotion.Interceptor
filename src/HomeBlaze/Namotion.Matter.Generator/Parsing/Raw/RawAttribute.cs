using Namotion.Matter.Generator.Model;

namespace Namotion.Matter.Generator.Parsing.Raw;

internal sealed record RawAttribute(uint Id, string Name, string? Type, string? EntryType, bool IsNullable, bool IsWritable, Conformance Conformance);
