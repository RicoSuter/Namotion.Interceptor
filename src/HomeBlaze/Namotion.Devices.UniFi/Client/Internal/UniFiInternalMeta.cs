using System.Text.Json.Serialization;

namespace Namotion.Devices.UniFi.Client.Internal;

// Declares only the fields that are read, see UniFiInternalResponse.
internal sealed record UniFiInternalMeta(
    [property: JsonPropertyName("rc")] string? ResultCode);
