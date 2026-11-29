using System.Text.Json.Serialization;

namespace Namotion.ZWave.NodeCache;

// IgnoreReadOnlyProperties keeps derived properties such as ZWaveProtocolInfo.CanSleep out of the file.
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    IgnoreReadOnlyProperties = true,
    WriteIndented = true)]
[JsonSerializable(typeof(ZWaveNetworkSnapshot))]
internal sealed partial class ZWaveNodeCacheJsonContext : JsonSerializerContext;
