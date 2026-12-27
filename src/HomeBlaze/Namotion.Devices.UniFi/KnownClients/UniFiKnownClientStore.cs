using System.Text.Json;
using HomeBlaze.Abstractions;

namespace Namotion.Devices.UniFi.KnownClients;

/// <summary>
/// Keeps the known clients in a JSON file.
/// </summary>
internal sealed class UniFiKnownClientStore(string filePath) : IUniFiKnownClientStore
{
    /// <summary>
    /// The name of the file in the data folder of the console.
    /// </summary>
    internal const string FileName = "known-clients.json";

    public KnownClientFile Load(out bool isCorrupt)
    {
        isCorrupt = false;
        try
        {
            using var stream = File.OpenRead(filePath);
            var file = JsonSerializer.Deserialize(stream, UniFiKnownClientJsonContext.Default.KnownClientFile);
            if (file?.Clients is not null)
            {
                return file;
            }

            isCorrupt = true;
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            // Nothing saved yet.
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            isCorrupt = true;
        }

        return new KnownClientFile(null, []);
    }

    public void Save(KnownClientFile file) =>
        AtomicFile.WriteAllBytes(filePath, JsonSerializer.SerializeToUtf8Bytes(file, UniFiKnownClientJsonContext.Default.KnownClientFile));
}
