using Namotion.Matter.Generator.Model;

namespace Namotion.Matter.Generator.Parsing.Raw.DataTypes;

internal sealed record RawEnumItem(ulong Value, string Name, Conformance Conformance);
