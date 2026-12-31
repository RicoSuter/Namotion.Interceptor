using Namotion.Matter.Generator.Parsing.Raw.DataTypes;

namespace Namotion.Matter.Generator.Parsing.Raw;

/// <summary>The data model as read from the matter.js export, before inheritance is resolved.</summary>
internal sealed record RawModel(
    IReadOnlyList<RawCluster> Clusters,
    IReadOnlyList<RawDataType> GlobalTypes,
    IReadOnlyList<RawAttribute> GlobalAttributes,
    IReadOnlyList<RawDeviceType> DeviceTypes,
    IReadOnlyDictionary<string, string> PropertyNames,
    IReadOnlyDictionary<(string Cluster, string Command), string> SharedCommandPayloads);
