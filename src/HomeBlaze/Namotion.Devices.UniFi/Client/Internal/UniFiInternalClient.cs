using System.Text.Json.Serialization;

namespace Namotion.Devices.UniFi.Client.Internal;

// Declares only the fields that are read, see UniFiInternalResponse.
internal sealed record UniFiInternalClient(
    [property: JsonPropertyName("mac")] string? MacAddress,
    [property: JsonPropertyName("essid")] string? Ssid,
    [property: JsonPropertyName("signal")] int? Signal);
