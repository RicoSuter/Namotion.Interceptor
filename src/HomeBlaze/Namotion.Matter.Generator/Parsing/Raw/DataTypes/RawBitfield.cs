using Namotion.Matter.Generator.Model;

namespace Namotion.Matter.Generator.Parsing.Raw.DataTypes;

internal sealed record RawBitfield(int FromBit, int ToBit, string Name, Conformance Conformance);
