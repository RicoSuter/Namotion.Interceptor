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

/// <summary>
/// A generated class. A concrete cluster has an <see cref="Id"/> and all its attributes, commands, events and features,
/// including inherited ones; a class without ID only declares types that clusters share.
/// </summary>
/// <param name="Name">The C# class name.</param>
/// <param name="SpecificationName">The cluster name in the specification.</param>
/// <param name="Id">The cluster ID, or null for a class of shared types.</param>
/// <param name="Revision">The cluster revision.</param>
/// <param name="BaseName">The class whose types this class inherits, or null.</param>
/// <param name="Conformance">The conformance of the cluster ID, such as provisional.</param>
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
    Conformance Conformance,
    IReadOnlyList<FeatureDefinition> Features,
    IReadOnlyList<AttributeDefinition> Attributes,
    IReadOnlyList<CommandDefinition> Commands,
    IReadOnlyList<EventDefinition> Events,
    IReadOnlyList<DataTypeDefinition> DataTypes);

/// <summary>A feature of a cluster, a bit of its FeatureMap attribute.</summary>
public sealed record FeatureDefinition(int Bit, string Code, string Name, string SpecificationName, string? Summary, Conformance Conformance);

/// <summary>An attribute.</summary>
public sealed record AttributeDefinition(
    uint Id,
    string Name,
    string SpecificationName,
    TypeReference Type,
    bool IsNullable,
    bool IsWritable,
    Conformance Conformance);

/// <summary>A command sent to a node (<see cref="IsRequest"/>) or a response or other command a node sends.</summary>
/// <param name="Id">The command ID.</param>
/// <param name="Name">The C# name.</param>
/// <param name="SpecificationName">The specification name.</param>
/// <param name="WireName">The command name matterjs-server takes.</param>
/// <param name="IsRequest">Whether a client sends the command to a node.</param>
/// <param name="ResponseName">The C# name of the response command, or null when the node answers with a status only.</param>
/// <param name="IsTimed">Whether the command requires a timed invoke.</param>
/// <param name="IsFabricScoped">Whether the command is fabric scoped.</param>
/// <param name="Fields">The fields.</param>
/// <param name="Payload">The payload record, or null for a command without fields.</param>
/// <param name="Conformance">The conformance.</param>
public sealed record CommandDefinition(
    uint Id,
    string Name,
    string SpecificationName,
    string WireName,
    bool IsRequest,
    string? ResponseName,
    bool IsTimed,
    bool IsFabricScoped,
    IReadOnlyList<FieldDefinition> Fields,
    TypeReference? Payload,
    Conformance Conformance);

/// <summary>An event.</summary>
/// <param name="Id">The event ID.</param>
/// <param name="Name">The C# name.</param>
/// <param name="SpecificationName">The specification name.</param>
/// <param name="WireName">The event name matterjs-server uses.</param>
/// <param name="Priority">The priority: <c>debug</c>, <c>info</c> or <c>critical</c>.</param>
/// <param name="Fields">The fields.</param>
/// <param name="Payload">The payload record, or null for an event without fields.</param>
/// <param name="Conformance">The conformance.</param>
public sealed record EventDefinition(
    uint Id,
    string Name,
    string SpecificationName,
    string WireName,
    string Priority,
    IReadOnlyList<FieldDefinition> Fields,
    TypeReference? Payload,
    Conformance Conformance);

/// <summary>A field of a struct, command or event.</summary>
/// <param name="Id">The field tag.</param>
/// <param name="Name">The C# property name.</param>
/// <param name="SpecificationName">The specification name.</param>
/// <param name="WireName">The field name matterjs-server uses.</param>
/// <param name="Type">The type.</param>
/// <param name="IsNullable">Whether the value can be null.</param>
/// <param name="IsOptional">Whether the field can be absent: any conformance other than mandatory without condition.</param>
/// <param name="Conformance">The conformance.</param>
public sealed record FieldDefinition(
    uint Id,
    string Name,
    string SpecificationName,
    string WireName,
    TypeReference Type,
    bool IsNullable,
    bool IsOptional,
    Conformance Conformance);

/// <summary>A type a generated class declares.</summary>
/// <param name="Name">The C# name.</param>
/// <param name="SpecificationName">The specification name, or the command or event name of a payload record.</param>
public abstract record DataTypeDefinition(string Name, string SpecificationName);

/// <summary>An enum.</summary>
public sealed record EnumDefinition(string Name, string SpecificationName, IReadOnlyList<EnumItemDefinition> Items)
    : DataTypeDefinition(Name, SpecificationName);

/// <summary>An enum item.</summary>
public sealed record EnumItemDefinition(ulong Value, string Name, string SpecificationName, string? Summary, Conformance Conformance);

/// <summary>A bitmap, generated as a <c>[Flags]</c> enum of <see cref="Underlying"/>.</summary>
public sealed record BitmapDefinition(string Name, string SpecificationName, PrimitiveType Underlying, IReadOnlyList<BitfieldDefinition> Bitfields)
    : DataTypeDefinition(Name, SpecificationName);

/// <summary>A bit, or a range of bits from <see cref="FromBit"/> to <see cref="ToBit"/>, of a bitmap.</summary>
public sealed record BitfieldDefinition(int FromBit, int ToBit, string Name, string SpecificationName, string? Summary, Conformance Conformance);

/// <summary>What a <see cref="StructDefinition"/> is generated for, which decides its Read and Write methods.</summary>
public enum StructKind
{
    /// <summary>A struct data type, read and written.</summary>
    Struct,

    /// <summary>The payload of a command a client sends, written.</summary>
    Request,

    /// <summary>The payload of a command a node sends, read.</summary>
    Response,

    /// <summary>The payload of an event, read.</summary>
    Event
}

/// <summary>A struct, or the payload record of a command or event.</summary>
public sealed record StructDefinition(string Name, string SpecificationName, StructKind Kind, bool IsFabricScoped, IReadOnlyList<FieldDefinition> Fields)
    : DataTypeDefinition(Name, SpecificationName);

/// <summary>A device type.</summary>
public sealed record DeviceTypeDefinition(uint Id, string Name, string SpecificationName, int Revision, string? DeviceClass);
