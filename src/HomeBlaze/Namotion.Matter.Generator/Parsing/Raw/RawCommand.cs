using Namotion.Matter.Generator.Model;

namespace Namotion.Matter.Generator.Parsing.Raw;

internal sealed record RawCommand(
    uint Id,
    string Name,
    bool IsRequest,
    string? Response,
    bool IsTimed,
    IReadOnlyList<RawField> Fields,
    Conformance Conformance);
