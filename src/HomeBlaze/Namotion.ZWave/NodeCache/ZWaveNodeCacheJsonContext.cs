using System.Text.Json.Serialization;

namespace Namotion.ZWave.NodeCache;

// IgnoreReadOnlyProperties keeps derived properties such as ZWaveProtocolInfo.CanSleep out of the file. Enums are written
// as names, so that inserting a member later does not shift the stored values.
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    IgnoreReadOnlyProperties = true,
    UseStringEnumConverter = true,
    WriteIndented = true)]
[JsonSerializable(typeof(ZWaveNetworkSnapshot))]
internal sealed partial class ZWaveNodeCacheJsonContext : JsonSerializerContext;
