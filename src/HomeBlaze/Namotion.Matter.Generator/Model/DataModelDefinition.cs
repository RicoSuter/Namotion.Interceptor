namespace Namotion.Matter.Generator.Model;

/// <summary>The resolved data model: the generated classes and the device types.</summary>
/// <param name="Version">The specification version of the data model, such as <c>1.6.1</c>.</param>
/// <param name="Clusters">The generated cluster classes, ordered by name: concrete clusters with an ID and classes holding the types shared by several clusters.</param>
/// <param name="Globals">The class of the global attributes and the global types the clusters use.</param>
/// <param name="DeviceTypes">The device types, ordered by ID.</param>
public sealed record DataModelDefinition(
    string Version,
    IReadOnlyList<ClusterDefinition> Clusters,
    ClusterDefinition Globals,
    IReadOnlyList<DeviceTypeDefinition> DeviceTypes);
