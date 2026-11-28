extern alias ZWaveGenerator;

using System.IO.Compression;
using System.Text.Json.Nodes;
using Namotion.ZWave.DeviceDatabase;
using ZWaveGenerator::Namotion.ZWave.Generator.DeviceDatabase;

namespace Namotion.ZWave.Tests.DeviceDatabase;

/// <summary>
/// The embedded device index of the library, decompressed.
/// </summary>
internal static class EmbeddedDeviceIndex
{
    private const string ResourceName = "Namotion.ZWave.DeviceDatabase.devices.json.gz";

    private static readonly Lazy<string> LazyJson = new(() =>
    {
        using var stream = typeof(ZWaveDeviceDatabase).Assembly.GetManifestResourceStream(ResourceName)!;
        return Decompress(stream);
    });

    /// <summary>The JSON of the embedded index.</summary>
    public static string Json => LazyJson.Value;

    /// <summary>The zwave-js commit the embedded index was built from, or null when its source names none.</summary>
    public static string? Commit
        => JsonNode.Parse(Json)?["source"]?.GetValue<string>() is { } source && source.StartsWith(DeviceIndexBuilder.ZWaveJsSourcePrefix, StringComparison.Ordinal)
            ? source[DeviceIndexBuilder.ZWaveJsSourcePrefix.Length..]
            : null;

    public static string Decompress(Stream compressed)
    {
        using var gzip = new GZipStream(compressed, CompressionMode.Decompress);
        using var reader = new StreamReader(gzip);
        return reader.ReadToEnd();
    }
}
