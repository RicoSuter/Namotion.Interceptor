using Namotion.Matter.Generator.Model.Types;

namespace Namotion.Matter.Generator.Model;

/// <summary>
/// A generated class. A concrete cluster has an <see cref="Id"/> and all its attributes, commands, events and features,
/// including inherited ones; a class without ID only declares types that clusters share.
/// </summary>
/// <param name="Name">The C# class name.</param>
/// <param name="SpecificationName">The cluster name in the specification.</param>
/// <param name="Id">The cluster ID, or null for a class of shared types.</param>
/// <param name="Revision">The cluster revision.</param>
/// <param name="BaseName">The class whose types this class inherits, or null.</param>
/// <param name="Features">The features by bit.</param>
/// <param name="Attributes">The attributes by ID.</param>
/// <param name="Commands">The commands by ID.</param>
/// <param name="Events">The events by ID.</param>
/// <param name="DataTypes">The enums, bitmaps, structs and payload records this class declares.</param>
public sealed record ClusterDefinition(
    string Name,
    string SpecificationName,
    uint? Id,
    int Revision,
    string? BaseName,
    IReadOnlyList<FeatureDefinition> Features,
    IReadOnlyList<AttributeDefinition> Attributes,
    IReadOnlyList<CommandDefinition> Commands,
    IReadOnlyList<EventDefinition> Events,
    IReadOnlyList<DataTypeDefinition> DataTypes);
