using System.Text.Json.Serialization;

namespace Namotion.Devices.UniFi.Client;

// The internal API of the Network application is not documented. These models declare only the fields that are read,
// so every other field of a response, including the device secrets of stat/device, is skipped by the parser. The
// arrays can hold null elements.

internal sealed record UniFiInternalResponse<T>(
    [property: JsonPropertyName("meta")] UniFiInternalMeta? Meta,
    [property: JsonPropertyName("data")] T?[]? Data)
    where T : class;

internal sealed record UniFiInternalMeta(
    [property: JsonPropertyName("rc")] string? ResultCode);

internal sealed record UniFiInternalDevice(
    [property: JsonPropertyName("mac")] string? MacAddress,
    [property: JsonPropertyName("has_temperature")] bool? HasTemperature,
    [property: JsonPropertyName("general_temperature")] decimal? Temperature,
    [property: JsonPropertyName("upgradable")] bool? IsUpgradable,
    [property: JsonPropertyName("upgrade_to_firmware")] string? UpgradeFirmwareVersion,
    [property: JsonPropertyName("port_table")] UniFiInternalPort?[]? Ports);

internal sealed record UniFiInternalPort(
    [property: JsonPropertyName("port_idx")] int? Index,
    [property: JsonPropertyName("poe_power"), JsonConverter(typeof(LenientDecimalConverter))] decimal? PoEPower);

internal sealed record UniFiInternalClient(
    [property: JsonPropertyName("mac")] string? MacAddress,
    [property: JsonPropertyName("essid")] string? Ssid,
    [property: JsonPropertyName("signal")] int? Signal);

[JsonSourceGenerationOptions(NumberHandling = JsonNumberHandling.AllowReadingFromString, GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(UniFiInternalResponse<UniFiInternalDevice>))]
[JsonSerializable(typeof(UniFiInternalResponse<UniFiInternalClient>))]
internal sealed partial class UniFiInternalJsonContext : JsonSerializerContext;
