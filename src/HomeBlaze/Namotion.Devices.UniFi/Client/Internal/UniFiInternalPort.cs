using System.Text.Json.Serialization;

namespace Namotion.Devices.UniFi.Client.Internal;

// Declares only the fields that are read, see UniFiInternalResponse.
internal sealed record UniFiInternalPort(
    [property: JsonPropertyName("port_idx")] int? Index,
    [property: JsonPropertyName("poe_power"), JsonConverter(typeof(LenientDecimalConverter))] decimal? PoEPower);
