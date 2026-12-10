using System.Text.Json;
using System.Text.Json.Serialization;
using HomeBlaze.Abstractions;
using Namotion.Interceptor;

namespace Namotion.Devices.UniFi;

/// <summary>
/// A client the console listed once. Only what is needed to show it again after a restart is kept.
/// </summary>
internal sealed record KnownClient(string MacAddress, string? Name, DateTimeOffset LastSeen);

/// <summary>
/// The content of the known client file: the site the clients were seen on and the clients.
/// </summary>
internal sealed record KnownClientFile(string? SiteId, IReadOnlyList<KnownClient> Clients);

internal interface IUniFiKnownClientStore
{
    /// <param name="isCorrupt">Whether the file exists but could not be read; the result is then empty, as for a missing file.</param>
    /// <returns>The content of the file, an empty file object when it is missing or unreadable. Never throws for that.</returns>
    KnownClientFile Load(out bool isCorrupt);

    /// <summary>
    /// Replaces the file with the content, atomically.
    /// </summary>
    /// <exception cref="IOException">The file could not be written.</exception>
    void Save(KnownClientFile file);
}

/// <summary>
/// Keeps the known clients in a JSON file.
/// </summary>
internal sealed class UniFiKnownClientStore(string filePath) : IUniFiKnownClientStore
{
    /// <param name="subject">The subject the store keeps the clients of.</param>
    /// <param name="hasDataDirectory">Whether a data directory exists, so that only the canonical path is missing when the result is null.</param>
    /// <returns>The store of the subject in <c>UniFi</c> below the data directory, named after the subject's canonical
    /// path, which unlike the subject id stays the same across restarts; null without a data directory or a canonical
    /// path.</returns>
    internal static UniFiKnownClientStore? TryCreate(IInterceptorSubject subject, out bool hasDataDirectory)
    {
        var dataDirectory = subject.Context.TryGetService<IDataDirectoryProvider>()?.DataDirectory;
        hasDataDirectory = dataDirectory is not null;
        if (dataDirectory is null)
        {
            return null;
        }

        var canonicalPath = subject.Context.TryGetService<ISubjectPathResolver>()?.GetPath(subject, PathStyle.Canonical);
        return string.IsNullOrEmpty(canonicalPath)
            ? null
            : new UniFiKnownClientStore(Path.Combine(dataDirectory, "UniFi", GetFileName(canonicalPath) + ".json"));
    }

    /// <returns>The file name, without the extension, for the canonical path of a subject: every character outside
    /// letters, digits, <c>-</c> and <c>_</c> becomes <c>_</c>.</returns>
    internal static string GetFileName(string canonicalPath) =>
        string.Create(canonicalPath.Length, canonicalPath, static (span, path) =>
        {
            for (var index = 0; index < path.Length; index++)
            {
                var character = path[index];
                span[index] = char.IsLetterOrDigit(character) || character is '-' or '_' ? character : '_';
            }
        });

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

    public void Save(KnownClientFile file)
    {
        var directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        // The temp file is next to the target so that the move is a rename within one volume.
        var temporaryPath = filePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = File.Create(temporaryPath))
            {
                JsonSerializer.Serialize(stream, file, UniFiKnownClientJsonContext.Default.KnownClientFile);
            }

            File.Move(temporaryPath, filePath, overwrite: true);
        }
        catch
        {
            File.Delete(temporaryPath);
            throw;
        }
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(KnownClientFile))]
internal sealed partial class UniFiKnownClientJsonContext : JsonSerializerContext;
