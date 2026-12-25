using Namotion.Matter.Generator.Parsing.Raw;

namespace Namotion.Matter.Generator.Parsing.RawDataTypes;

internal sealed record RawStruct(string Name, bool IsFabricScoped, IReadOnlyList<RawField> Fields) : RawDataType(Name);
