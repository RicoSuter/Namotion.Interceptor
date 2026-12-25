namespace HomeBlaze.Plugins;

/// <summary>
/// A marker file in the plugin cache folder that asks for the cache to be emptied at the next start.
/// </summary>
internal static class PluginCacheMarker
{
    public const string FileName = ".clear-on-start";

    private static readonly Lock Lock = new();
    private static readonly HashSet<string> ProcessedCacheDirectories = new(PathComparer);

    private static StringComparer PathComparer => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private static StringComparison PathComparison => OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    public static void Request(string cacheDirectory)
    {
        Directory.CreateDirectory(cacheDirectory);
        File.WriteAllText(Path.Combine(cacheDirectory, FileName), string.Empty);
    }

    /// <summary>
    /// Empties the cache folder when a clear was requested, at most once per process for each folder, so a loader created at run time never deletes files in use.
    /// </summary>
    /// <returns>True when the cache was cleared, false when there was no request or the clear failed (the marker then stays).</returns>
    public static bool ClearIfRequested(string cacheDirectory)
    {
        return ClearIfRequested(cacheDirectory, Directory.Move, path => Directory.Delete(path, recursive: true));
    }

    internal static bool ClearIfRequested(string cacheDirectory, Action<string, string> move, Action<string> delete)
    {
        var fullPath = Path.GetFullPath(cacheDirectory);
        lock (Lock)
        {
            if (!ProcessedCacheDirectories.Add(fullPath))
            {
                return false;
            }

            var markerPath = Path.Combine(fullPath, FileName);
            if (!File.Exists(markerPath))
            {
                return false;
            }

            try
            {
                // The move first, so a failure never leaves a half deleted package that the loader would use.
                foreach (var directory in Directory.GetDirectories(fullPath))
                {
                    var trashPath = $"{directory}.deleting-{Guid.NewGuid():N}";
                    move(directory, trashPath);
                    delete(trashPath);
                }

                File.Delete(markerPath);
                return true;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
    }

    public static void ThrowIfFeedFolder(string cacheDirectory, IEnumerable<string> localFeedDirectories)
    {
        var cache = WithTrailingSeparator(cacheDirectory);
        foreach (var feedDirectory in localFeedDirectories)
        {
            var feed = WithTrailingSeparator(feedDirectory);
            if (feed.StartsWith(cache, PathComparison))
            {
                throw new InvalidOperationException(
                    $"The plugin cache folder must not be a feed folder or contain one: '{cacheDirectory}' and '{feedDirectory}'.");
            }
        }
    }

    private static string WithTrailingSeparator(string path)
    {
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)) + Path.DirectorySeparatorChar;
    }
}
