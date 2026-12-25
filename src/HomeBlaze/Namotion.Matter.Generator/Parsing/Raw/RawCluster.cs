using Namotion.Matter.Generator.Parsing.Raw.DataTypes;

namespace Namotion.Matter.Generator.Parsing.Raw;

/// <summary>A cluster as matter.js names it: type names as text and no inheritance resolved.</summary>
internal sealed record RawCluster(
    string Name,
    uint? Id,
    int Revision,
    string? BaseName,
    IReadOnlyList<RawFeature> Features,
    IReadOnlyList<RawDataType> DataTypes,
    IReadOnlyList<RawAttribute> Attributes,
    IReadOnlyList<RawCommand> Commands,
    IReadOnlyList<RawEvent> Events)
{
    public static RawCluster Empty(string name, int revision) => new(name, null, revision, null, [], [], [], [], []);
}
