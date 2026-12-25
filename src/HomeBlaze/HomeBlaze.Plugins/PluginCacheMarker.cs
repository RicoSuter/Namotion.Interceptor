using Microsoft.Extensions.Logging;

namespace HomeBlaze.Plugins;

/// <summary>
/// A marker file in the plugin cache folder that asks for the cache to be cleared of its unpacked packages at the next start.
/// </summary>
internal static class PluginCacheMarker
{
    public const string FileName = ".clear-on-start";

    private static readonly Lock Lock = new();
    private static readonly HashSet<string> ProcessedCacheDirectories =
        new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    // A link is never followed, so a clear never deletes package folders outside the cache folder. An inaccessible
    // folder still fails the clear, which keeps the marker.
    private static readonly EnumerationOptions SkipLinks = new()
    {
        AttributesToSkip = FileAttributes.ReparsePoint,
        IgnoreInaccessible = false,
    };

    private static StringComparison PathComparison => OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    public static void Request(string cacheDirectory)
    {
        Directory.CreateDirectory(cacheDirectory);
        File.WriteAllText(Path.Combine(cacheDirectory, FileName), string.Empty);
    }

    /// <summary>
    /// Deletes the unpacked packages, the <c>{id}/{version}</c> folders that hold a <c>.nuspec</c>, when a clear was requested,
    /// at most once per process for each cache folder. Anything else in the cache folder stays.
    /// </summary>
    /// <returns>True when the cache was cleared, false when there was no request or the clear failed (the marker then stays).</returns>
    public static bool ClearIfRequested(string cacheDirectory, ILogger logger)
    {
        return ClearIfRequested(cacheDirectory, logger, Directory.Move, path => Directory.Delete(path, recursive: true));
    }

    internal static bool ClearIfRequested(string cacheDirectory, ILogger logger, Action<string, string> move, Action<string> delete)
    {
        var fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(cacheDirectory));
        lock (Lock)
        {
            // Also recorded without a marker, so a loader created at run time never deletes packages in use.
            if (!ProcessedCacheDirectories.Add(fullPath))
            {
                return false;
            }

            var markerPath = Path.Combine(fullPath, FileName);
            if (!File.Exists(markerPath))
            {
                return false;
            }

            var nestedDirectory = ProcessedCacheDirectories.FirstOrDefault(other => other != fullPath && IsNested(fullPath, other));
            if (nestedDirectory is not null)
            {
                // The other folder's plugins may be in use, and a clear would delete their packages.
                logger.LogWarning(
                    "The plugin cache '{CacheDirectory}' was not cleared because it contains or lies inside the plugin cache '{OtherDirectory}' of another provider. The request stays.",
                    fullPath, nestedDirectory);
                return false;
            }

            try
            {
                // Only the {id}/{version} folders of unpacked packages, so a cache folder that also holds other data keeps it.
                var packageDirectories = Directory.GetDirectories(fullPath, "*", SkipLinks)
                    .SelectMany(directory => Directory.GetDirectories(directory, "*", SkipLinks))
                    .Where(directory => Directory.EnumerateFiles(directory, "*.nuspec").Any());
                foreach (var directory in packageDirectories)
                {
                    // The move first, so a failure never leaves a half deleted package that the loader would use.
                    var trashPath = $"{directory}.deleting-{Guid.NewGuid():N}";
                    move(directory, trashPath);
                    delete(trashPath);
                }

                File.Delete(markerPath);
                logger.LogInformation("Cleared the plugin cache as requested.");
                return true;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning(exception, "The plugin cache could not be cleared: {Reason} It is tried again at the next start.", exception.Message);
                return false;
            }
        }
    }

    /// <summary>
    /// Throws when the cache folder is a filesystem root, or is or contains one of the local feed folders.
    /// </summary>
    public static void ThrowIfFeedFolder(string cacheDirectory, IEnumerable<string> localFeedDirectories)
    {
        var cache = WithTrailingSeparator(cacheDirectory);
        if (cache == Path.GetPathRoot(cache))
        {
            throw new InvalidOperationException($"The plugin cache folder must not be a filesystem root: '{cacheDirectory}'.");
        }

        foreach (var feedDirectory in localFeedDirectories)
        {
            if (WithTrailingSeparator(feedDirectory).StartsWith(cache, PathComparison))
            {
                throw new InvalidOperationException(
                    $"The plugin cache folder must not be a feed folder or contain one: '{cacheDirectory}' and '{feedDirectory}'.");
            }
        }
    }

    private static bool IsNested(string first, string second)
    {
        var firstWithSeparator = WithTrailingSeparator(first);
        var secondWithSeparator = WithTrailingSeparator(second);
        return firstWithSeparator.StartsWith(secondWithSeparator, PathComparison)
            || secondWithSeparator.StartsWith(firstWithSeparator, PathComparison);
    }

    private static string WithTrailingSeparator(string path)
    {
        var fullPath = Path.GetFullPath(path);
        return Path.EndsInDirectorySeparator(fullPath) ? fullPath : fullPath + Path.DirectorySeparatorChar;
    }
}
