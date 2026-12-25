using Namotion.Matter.Generator.Model;

namespace Namotion.Matter.Generator.Parsing.RawDataTypes;

internal sealed record RawEnumItem(ulong Value, string Name, Conformance Conformance);
