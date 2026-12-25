using Namotion.Matter.Generator.Model;

namespace Namotion.Matter.Generator.Parsing.RawDataTypes;

internal sealed record RawBitfield(int FromBit, int ToBit, string Name, Conformance Conformance);
