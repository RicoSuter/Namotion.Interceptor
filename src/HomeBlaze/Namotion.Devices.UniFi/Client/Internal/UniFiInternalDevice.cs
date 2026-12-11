using System.Text.Json.Serialization;

namespace Namotion.Devices.UniFi.Client.Internal;

// Declares only the fields that are read, so the device secrets of stat/device are skipped, see UniFiInternalResponse.
internal sealed record UniFiInternalDevice(
    [property: JsonPropertyName("mac")] string? MacAddress,
    [property: JsonPropertyName("has_temperature")] bool? HasTemperature,
    [property: JsonPropertyName("general_temperature")] decimal? Temperature,
    [property: JsonPropertyName("upgradable")] bool? IsUpgradable,
    [property: JsonPropertyName("upgrade_to_firmware")] string? UpgradeFirmwareVersion,
    [property: JsonPropertyName("port_table")] UniFiInternalPort?[]? Ports);
