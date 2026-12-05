using System.Globalization;
using System.Text.Json;

namespace Namotion.ZWave.NodeCache;

/// <summary>
/// Stores each network as <c>&lt;homeId&gt;.json</c> (8 hexadecimal digits) in a directory. A save writes a temporary
/// file, flushes it to the disk and renames it over the old file, so a crash leaves the old or the new file, never a
/// partial one.
/// </summary>
public sealed class JsonFileNodeCache : IZWaveNodeCache
{
    private const int BufferSize = 4096;

    private readonly string _directory;

    /// <exception cref="ArgumentNullException"><paramref name="directory"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="directory"/> is empty or white space.</exception>
    public JsonFileNodeCache(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _directory = directory;
    }

    /// <inheritdoc />
    /// <exception cref="InvalidDataException">The file is not valid JSON or a snapshot of the current format version without nodes.</exception>
    /// <exception cref="IOException">The file could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">The file must not be read.</exception>
    public async ValueTask<ZWaveNetworkSnapshot?> LoadAsync(uint homeId, CancellationToken cancellationToken)
    {
        FileStream stream;
        try
        {
            stream = new FileStream(GetPath(homeId), FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, FileOptions.Asynchronous);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }

        await using (stream.ConfigureAwait(false))
        {
            ZWaveNetworkSnapshot? snapshot;
            try
            {
                snapshot = await JsonSerializer.DeserializeAsync(stream, ZWaveNodeCacheJsonContext.Default.ZWaveNetworkSnapshot, cancellationToken).ConfigureAwait(false);
            }
            catch (JsonException exception)
            {
                // Without the path, as it holds the home ID.
                throw new InvalidDataException("The Z-Wave node cache file is not valid JSON.", exception);
            }

            if (snapshot is null)
            {
                throw new InvalidDataException("The Z-Wave node cache file holds no snapshot.");
            }

            if (snapshot.FormatVersion != ZWaveNetworkSnapshot.CurrentFormatVersion)
            {
                return null;
            }

            return snapshot.Nodes.IsDefault
                ? throw new InvalidDataException("The Z-Wave node cache file has no nodes.")
                : snapshot;
        }
    }

    /// <inheritdoc />
    /// <exception cref="ArgumentNullException"><paramref name="snapshot"/> is null.</exception>
    /// <exception cref="IOException">The file could not be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The file must not be written.</exception>
    public async ValueTask SaveAsync(uint homeId, ZWaveNetworkSnapshot snapshot, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        Directory.CreateDirectory(_directory);
        var path = GetPath(homeId);
        var temporaryPath = path + ".tmp";
        var stream = new FileStream(temporaryPath, FileMode.Create, FileAccess.Write, FileShare.None, BufferSize, FileOptions.Asynchronous);
        await using (stream.ConfigureAwait(false))
        {
            await JsonSerializer.SerializeAsync(stream, snapshot, ZWaveNodeCacheJsonContext.Default.ZWaveNetworkSnapshot, cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);

            // Before the rename, so that the new name never points to data that is not on the disk yet.
            stream.Flush(flushToDisk: true);
        }

        File.Move(temporaryPath, path, overwrite: true);
    }

    private string GetPath(uint homeId) => Path.Combine(_directory, homeId.ToString("X8", CultureInfo.InvariantCulture) + ".json");
}
