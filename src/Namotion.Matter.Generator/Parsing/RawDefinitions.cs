using Namotion.Matter.Generator.Model;

namespace Namotion.Matter.Generator.Parsing;

// The data model as matter.js names it: type names as text and no inheritance resolved.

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

internal sealed record RawFeature(int Bit, string Code, string Name, string? Summary, Conformance Conformance);

internal abstract record RawDataType(string Name);

internal sealed record RawEnum(string Name, IReadOnlyList<RawEnumItem> Items) : RawDataType(Name);

internal sealed record RawEnumItem(ulong Value, string Name, string? Summary, Conformance Conformance);

internal sealed record RawBitmap(string Name, IReadOnlyList<RawBitfield> Bitfields) : RawDataType(Name);

internal sealed record RawBitfield(int FromBit, int ToBit, string Name, string? Summary, Conformance Conformance);

internal sealed record RawStruct(string Name, bool IsFabricScoped, IReadOnlyList<RawField> Fields) : RawDataType(Name);

internal sealed record RawNumber(string Name, string Type) : RawDataType(Name);

internal sealed record RawField(uint Id, string Name, string? Type, string? EntryType, bool IsNullable, Conformance Conformance);

internal sealed record RawAttribute(uint Id, string Name, string? Type, string? EntryType, bool IsNullable, bool IsWritable, Conformance Conformance);

internal sealed record RawCommand(
    uint Id,
    string Name,
    bool IsRequest,
    string? Response,
    bool IsTimed,
    bool IsFabricScoped,
    IReadOnlyList<RawField> Fields,
    Conformance Conformance);

internal sealed record RawEvent(uint Id, string Name, string? Priority, IReadOnlyList<RawField> Fields, Conformance Conformance);

internal sealed record RawDeviceType(uint Id, string Name, int Revision, string? DeviceClass);
