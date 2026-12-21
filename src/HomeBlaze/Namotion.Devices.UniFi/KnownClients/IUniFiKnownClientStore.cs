namespace Namotion.Devices.UniFi.KnownClients;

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
