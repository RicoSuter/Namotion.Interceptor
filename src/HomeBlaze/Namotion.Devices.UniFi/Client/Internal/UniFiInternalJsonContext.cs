using System.Text.Json.Serialization;

namespace Namotion.Devices.UniFi.Client.Internal;

[JsonSourceGenerationOptions(NumberHandling = JsonNumberHandling.AllowReadingFromString, GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(UniFiInternalResponse<UniFiInternalDevice>))]
[JsonSerializable(typeof(UniFiInternalResponse<UniFiInternalClient>))]
internal sealed partial class UniFiInternalJsonContext : JsonSerializerContext;
