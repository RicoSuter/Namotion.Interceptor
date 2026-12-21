using System.Text.Json.Serialization;

namespace Namotion.Devices.UniFi.Client.Internal;

// The internal API of the Network application is not documented. These models declare only the fields that are read,
// so every other field of a response, including the device secrets of stat/device, is skipped by the parser. The
// arrays can hold null elements.
internal sealed record UniFiInternalResponse<T>(
    [property: JsonPropertyName("meta")] UniFiInternalMeta? Meta,
    [property: JsonPropertyName("data")] T?[]? Data)
    where T : class;
