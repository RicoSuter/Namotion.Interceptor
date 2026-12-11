using System.Text.Json.Serialization;

namespace Namotion.Devices.UniFi.KnownClients;

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(KnownClientFile))]
internal sealed partial class UniFiKnownClientJsonContext : JsonSerializerContext;
