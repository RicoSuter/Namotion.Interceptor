using Namotion.Matter.Generator.Model;

namespace Namotion.Matter.Generator.Parsing.Raw;

internal sealed record RawEvent(uint Id, string Name, string? Priority, IReadOnlyList<RawField> Fields, Conformance Conformance);
