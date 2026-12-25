using Namotion.Matter.Generator.Model;

namespace Namotion.Matter.Generator.Parsing.Raw;

internal sealed record RawField(uint Id, string Name, string? Type, string? EntryType, bool IsNullable, Conformance Conformance);
