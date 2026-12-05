using System.Collections.Frozen;
using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using Namotion.ZWave.DeviceDatabase;

namespace Namotion.ZWave.Generator.DeviceDatabase;

/// <summary>
/// Builds the device index from the config directory of a zwave-js checkout (packages/config/config).
/// </summary>
internal static class DeviceIndexBuilder
{
    // The OS field of the gzip header and its value "unknown" (RFC 1952).
    private const int GzipOperatingSystemOffset = 9;
    private const byte GzipUnknownOperatingSystem = 0xFF;

    /// <summary>The source of an index built from a zwave-js commit is this prefix followed by the commit.</summary>
    public const string ZWaveJsSourcePrefix = "zwave-js ";

    private const string ManufacturersFile = "manufacturers.json";

    // zwave-js writes devices/index.json and fulltext_index.json into a checkout it ran in; they are no device files.
    private const string GeneratedIndexSuffix = "index.json";

    private static readonly FrozenSet<string> CommentLevels = FrozenSet.Create(StringComparer.Ordinal, "info", "warning", "error");

    private static readonly FrozenSet<string> DeviceProperties = FrozenSet.Create(
        StringComparer.Ordinal, "manufacturer", "manufacturerId", "label", "description", "devices", "firmwareVersion", "preferred", "metadata");

    /// <exception cref="InvalidDataException">
    /// A device file is invalid: bad JSON, a missing field or import, an empty text other than an unconditional
    /// description, a label whose last variant is conditional, a manual that is no http or https link, an unknown
    /// comment level, an unparsable condition or firmware version.
    /// </exception>
    public static ZWaveDeviceIndex Build(string configDirectory, string source)
    {
        var fullConfigDirectory = Path.GetFullPath(configDirectory);
        var devicesDirectory = Path.Combine(fullConfigDirectory, "devices");
        var reader = new DeviceFileReader(devicesDirectory);
        var entries = Directory.EnumerateFiles(devicesDirectory, "*.json", SearchOption.AllDirectories)
            .Where(path => !reader.Relative(path).Split('/').Contains("templates") && !path.EndsWith(GeneratedIndexSuffix, StringComparison.Ordinal))
            .Select(path => CreateEntry(reader, path))
            .OrderBy(entry => entry.ManufacturerId)
            .ThenBy(entry => entry.File, StringComparer.Ordinal)
            .ToList();

        return new ZWaveDeviceIndex(ZWaveDeviceIndex.CurrentFormatVersion, source, ReadManufacturers(fullConfigDirectory), entries);
    }

    /// <summary>
    /// Serializes the index as gzip-compressed JSON with the operating system "unknown" in the header. The same index
    /// always gives the same JSON; the compressed bytes can differ between .NET runtimes, whose zlib versions differ.
    /// </summary>
    public static byte[] Serialize(ZWaveDeviceIndex index)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            JsonSerializer.Serialize(gzip, index, ZWaveDeviceIndexJsonContext.Default.ZWaveDeviceIndex);
        }

        // The compressor writes the platform into the OS field of the gzip header; "unknown" keeps it out of the bytes.
        var bytes = output.ToArray();
        bytes[GzipOperatingSystemOffset] = GzipUnknownOperatingSystem;
        return bytes;
    }

    private static List<ZWaveDeviceIndexManufacturer> ReadManufacturers(string configDirectory)
    {
        try
        {
            var manufacturers = JsonNode.Parse(File.ReadAllText(Path.Combine(configDirectory, ManufacturersFile)), documentOptions: DeviceFileReader.Options) as JsonObject
                ?? throw new InvalidDataException("is not a JSON object");
            var result = manufacturers
                .Select(pair => new ZWaveDeviceIndexManufacturer(ParseId(pair.Key), pair.Value?.GetValue<string>() ?? throw new InvalidDataException($"lacks the name of {pair.Key}")))
                .OrderBy(manufacturer => manufacturer.Id)
                .ToList();
            for (var index = 1; index < result.Count; index++)
            {
                if (result[index].Id == result[index - 1].Id)
                {
                    throw new InvalidDataException($"has the manufacturer ID 0x{result[index].Id:x4} twice");
                }
            }

            return result;
        }
        catch (Exception exception) when (exception is JsonException or InvalidDataException or InvalidOperationException)
        {
            throw new InvalidDataException($"{ManufacturersFile}: {exception.Message}", exception);
        }
    }

    private static ZWaveDeviceIndexEntry CreateEntry(DeviceFileReader reader, string path)
    {
        var file = reader.Relative(path);
        try
        {
            var device = reader.ReadResolved(path, DeviceProperties);
            var metadata = device["metadata"] as JsonObject ?? [];
            var firmware = device["firmwareVersion"] as JsonObject ?? throw new InvalidDataException("lacks firmwareVersion");
            return new ZWaveDeviceIndexEntry(
                file,
                ParseId(RequiredString(device, "manufacturerId")),
                RequiredString(device, "manufacturer"),
                Products(device["devices"]),
                ParseVersion(RequiredString(firmware, "min")),
                ParseVersion(RequiredString(firmware, "max")),
                device["preferred"]?.GetValue<bool>() ?? false,
                Label(device["label"]),
                Description(device["description"]),
                Variants(metadata["inclusion"], "inclusion"),
                Variants(metadata["exclusion"], "exclusion"),
                Variants(metadata["reset"], "reset"),
                Variants(metadata["wakeup"], "wakeup"),
                Manual(metadata["manual"]),
                Comments(metadata["comments"]));
        }
        catch (Exception exception) when (exception is InvalidDataException or InvalidOperationException or FormatException)
        {
            throw new InvalidDataException($"{file}: {exception.Message}", exception);
        }
    }

    private static List<ZWaveDeviceIndexProduct> Products(JsonNode? node)
        => (node as JsonArray ?? throw new InvalidDataException("lacks devices"))
            .Select(item => item as JsonObject ?? throw new InvalidDataException("devices has an entry that is no object"))
            .Select(product => new ZWaveDeviceIndexProduct(ParseId(RequiredString(product, "productType")), ParseId(RequiredString(product, "productId"))))
            .ToList();

    private static List<ZWaveDeviceIndexVariant> Label(JsonNode? node)
    {
        var label = Variants(node, "label");
        if (label.Count == 0)
        {
            throw new InvalidDataException("lacks label");
        }

        return label[^1].If is null ? label : throw new InvalidDataException("has a label whose last entry is conditional");
    }

    // Device files without a description have an empty one; it is the only empty text they have.
    private static List<ZWaveDeviceIndexVariant> Description(JsonNode? node)
        => node is JsonValue value && value.GetValue<string>().Length == 0 ? [] : Variants(node, "description");

    private static List<ZWaveDeviceIndexVariant> Manual(JsonNode? node)
    {
        var manual = Variants(node, "manual");
        return manual.Find(variant => !ZWaveDeviceIndex.TryParseManualUrl(variant.Value, out _)) is { } invalid
            ? throw new InvalidDataException($"has the manual '{invalid.Value}', which is no http or https link")
            : manual;
    }

    // A plain string, or a list of { "$if", "value" } entries whose last entry may be a plain string.
    private static List<ZWaveDeviceIndexVariant> Variants(JsonNode? node, string property)
    {
        switch (node)
        {
            case null:
                return [];
            case JsonValue value:
                return [new ZWaveDeviceIndexVariant(null, NonEmpty(value.GetValue<string>(), property))];
            case JsonArray array:
                var variants = new List<ZWaveDeviceIndexVariant>(array.Count);
                for (var index = 0; index < array.Count; index++)
                {
                    variants.Add(array[index] switch
                    {
                        JsonObject item => new ZWaveDeviceIndexVariant(Condition(item), NonEmpty(RequiredString(item, "value"), property)),
                        JsonValue last when index == array.Count - 1 => new ZWaveDeviceIndexVariant(null, NonEmpty(last.GetValue<string>(), property)),
                        _ => throw new InvalidDataException($"{property} has an unconditional entry before its last entry")
                    });
                }

                return variants;
            default:
                throw new InvalidDataException($"{property} is neither a string nor a list of conditional strings");
        }
    }

    private static string NonEmpty(string text, string property)
        => text.Length > 0 ? text : throw new InvalidDataException($"has an empty {property}");

    private static List<ZWaveDeviceIndexComment> Comments(JsonNode? node) => node switch
    {
        null => [],
        JsonObject comment => [Comment(comment)],
        JsonArray comments => comments.Select(comment => Comment(comment as JsonObject ?? throw new InvalidDataException("comments has an entry that is no object"))).ToList(),
        _ => throw new InvalidDataException("comments is neither an object nor a list")
    };

    private static ZWaveDeviceIndexComment Comment(JsonObject comment)
        => new(Condition(comment), CommentLevel(RequiredString(comment, "level")), NonEmpty(RequiredString(comment, "text"), "comment text"));

    private static string CommentLevel(string level)
        => CommentLevels.Contains(level) ? level : throw new InvalidDataException($"has the comment level '{level}', which is not info, warning or error");

    // Every condition is parsed here, so the runtime never meets one it cannot parse.
    private static string? Condition(JsonObject item)
    {
        if (item["$if"] is not JsonValue condition)
        {
            return null;
        }

        var text = condition.GetValue<string>();
        ZWaveDeviceCondition.Parse(text);
        return text;
    }

    private static string RequiredString(JsonObject node, string property)
        => node[property] is JsonValue value ? value.GetValue<string>() : throw new InvalidDataException($"lacks {property}");

    private static ushort ParseId(string text)
        => text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && ushort.TryParse(text.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var id)
            ? id
            : throw new InvalidDataException($"'{text}' is no hexadecimal ID");

    private static string ParseVersion(string text)
        => ZWaveVersion.TryParse(text, out _) ? text : throw new InvalidDataException($"'{text}' is no firmware version");
}
