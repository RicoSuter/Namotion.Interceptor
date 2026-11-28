using System.Text.Json;
using Namotion.Matter.Generator.Model;

namespace Namotion.Matter.Generator.Parsing;

/// <summary>The data model as read from the matter.js export, before inheritance is resolved.</summary>
internal sealed record RawModel(
    IReadOnlyList<RawCluster> Clusters,
    IReadOnlyList<RawDataType> GlobalTypes,
    IReadOnlyList<RawAttribute> GlobalAttributes,
    IReadOnlyList<RawDeviceType> DeviceTypes,
    IReadOnlyDictionary<string, string> PropertyNames,
    IReadOnlyDictionary<(string Cluster, string Command), string> SharedCommandPayloads);

/// <summary>
/// Reads the JSON export of matter.js's model (<c>export-model.mjs</c>) into raw definitions. Names are matter.js's;
/// a property name, matter.js's wire name, defaults to the name with a lower case first letter.
/// </summary>
internal sealed class MatterJsModelReader
{
    private readonly Dictionary<string, string> _propertyNames = new(StringComparer.Ordinal);
    private readonly Dictionary<(string, string), string> _sharedCommandPayloads = [];

    public static RawModel Read(JsonElement root)
    {
        var reader = new MatterJsModelReader();
        var clusters = Array(root, "clusters").Select(reader.ReadCluster).ToArray();
        return new RawModel(
            clusters,
            Array(root, "globalTypes").Select(reader.ReadDataType).ToArray(),
            Array(root, "globalAttributes").Select(element => reader.ReadAttribute(element)).ToArray(),
            Array(root, "deviceTypes").Select(reader.ReadDeviceType).ToArray(),
            reader._propertyNames,
            reader._sharedCommandPayloads);
    }

    private RawCluster ReadCluster(JsonElement element)
    {
        var name = Name(element);
        var id = OptionalUInt(element, "id");
        foreach (var command in Array(element, "commands").Where(command => command.TryGetProperty("payloadOf", out _)))
        {
            _sharedCommandPayloads[(name, Name(command))] = command.GetProperty("payloadOf").GetString()!;
        }

        return new RawCluster(
            name,
            id,
            element.GetProperty("revision").GetInt32(),
            OptionalString(element, "base"),
            Array(element, "features").Select(feature => new RawFeature(
                feature.GetProperty("bit").GetInt32(), feature.GetProperty("code").GetString()!, Name(feature), null, ReadConformance(feature))).ToArray(),
            Array(element, "datatypes").Select(ReadDataType).ToArray(),
            Array(element, "attributes").Select(ReadAttribute).ToArray(),
            Array(element, "commands").Select(ReadCommand).ToArray(),
            Array(element, "events").Select(@event => new RawEvent(
                UInt(@event, "id"), Name(@event), OptionalString(@event, "priority"), ReadFields(@event), ReadConformance(@event))).ToArray());
    }

    private RawDataType ReadDataType(JsonElement element)
    {
        var name = Name(element);
        return element.GetProperty("kind").GetString() switch
        {
            "enum" => new RawEnum(name, Array(element, "items")
                .Select(item => new RawEnumItem(item.GetProperty("value").GetUInt64(), Name(item), null, ReadConformance(item))).ToArray()),
            "bitmap" => new RawBitmap(name, Array(element, "bits")
                .Select(bit => new RawBitfield(bit.GetProperty("from").GetInt32(), bit.GetProperty("to").GetInt32(), Name(bit), null, ReadConformance(bit))).ToArray()),
            "struct" => new RawStruct(name, Flag(element, "fabricScoped"), ReadFields(element)),
            "alias" => new RawNumber(name, element.GetProperty("base").GetString()!),
            var kind => throw new InvalidDataException($"{name}: unknown datatype kind '{kind}'.")
        };
    }

    private RawAttribute ReadAttribute(JsonElement element) => new(
        UInt(element, "id"), Name(element), OptionalString(element, "type"), OptionalString(element, "entry"),
        Flag(element, "nullable"), Flag(element, "writable"), ReadConformance(element));

    private RawCommand ReadCommand(JsonElement element) => new(
        UInt(element, "id"),
        Name(element),
        element.GetProperty("direction").GetString() == "request",
        OptionalString(element, "response"),
        Flag(element, "timed"),
        Flag(element, "fabricScoped"),
        ReadFields(element),
        ReadConformance(element));

    private RawField[] ReadFields(JsonElement element) => Array(element, "fields")
        .Select(field => new RawField(UInt(field, "id"), Name(field), OptionalString(field, "type"), OptionalString(field, "entry"), Flag(field, "nullable"), ReadConformance(field)))
        .ToArray();

    private RawDeviceType ReadDeviceType(JsonElement element)
        => new(UInt(element, "id"), Name(element), element.GetProperty("revision").GetInt32(), OptionalString(element, "class"));

    private static Conformance ReadConformance(JsonElement element)
    {
        var kind = element.GetProperty("conformance").GetString() switch
        {
            "none" => ConformanceKind.None,
            "mandatory" => ConformanceKind.Mandatory,
            "optional" => ConformanceKind.Optional,
            "provisional" => ConformanceKind.Provisional,
            "deprecated" => ConformanceKind.Deprecated,
            "disallowed" => ConformanceKind.Disallowed,
            "described" => ConformanceKind.Described,
            var other => throw new InvalidDataException($"Unknown conformance '{other}'.")
        };
        return new Conformance(kind, Flag(element, "conditional"));
    }

    // Records the property name of a name; it is a function of the name in matter.js, so one entry serves every use.
    private string Name(JsonElement element)
    {
        var name = element.GetProperty("name").GetString()!;
        if (element.TryGetProperty("propertyName", out var propertyName))
        {
            _propertyNames[name] = propertyName.GetString()!;
        }

        return name;
    }

    private static IEnumerable<JsonElement> Array(JsonElement element, string name)
        => element.TryGetProperty(name, out var array) ? array.EnumerateArray() : [];

    private static uint UInt(JsonElement element, string name) => element.GetProperty(name).GetUInt32();

    private static uint? OptionalUInt(JsonElement element, string name) => element.TryGetProperty(name, out var value) ? value.GetUInt32() : null;

    private static string? OptionalString(JsonElement element, string name) => element.TryGetProperty(name, out var value) ? value.GetString() : null;

    private static bool Flag(JsonElement element, string name) => element.TryGetProperty(name, out var value) && value.GetBoolean();
}
