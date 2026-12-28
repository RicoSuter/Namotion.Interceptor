using System.IO.Compression;
using NuGet.Frameworks;

namespace Namotion.NuGet.Plugins.Loading;

/// <summary>
/// Extracts NuGet packages to a cache directory and resolves assembly paths.
/// </summary>
internal class PackageExtractor
{
    /// <summary>
    /// Gets the target framework of the running runtime, for which packages are resolved and loaded.
    /// </summary>
    internal static NuGetFramework CurrentFramework { get; } =
        NuGetFramework.Parse($"net{Environment.Version.Major}.{Environment.Version.Minor}");

    private const int MoveAttempts = 5;

    private readonly string _cacheDirectory;

    public PackageExtractor(string cacheDirectory)
    {
        _cacheDirectory = cacheDirectory;
    }

    /// <summary>
    /// Extracts a package stream to cache and returns assembly file paths for the best matching TFM.
    /// </summary>
    public IReadOnlyList<string> ExtractAndGetAssemblyPaths(
        string packageName, string packageVersion, Stream packageStream)
    {
        var packagePath = ExtractToCache(packageName, packageVersion, packageStream);
        return GetAssemblyPaths(packagePath);
    }

    /// <summary>
    /// Gets assembly paths from an already-extracted package cache directory.
    /// </summary>
    public IReadOnlyList<string> GetAssemblyPaths(string packagePath)
    {
        var libPath = Path.Combine(packagePath, "lib");
        if (!Directory.Exists(libPath))
        {
            return [];
        }

        var nearestFolder = GetNearestFrameworkFolder(Directory.GetDirectories(libPath).Select(directory => Path.GetFileName(directory)));
        return nearestFolder != null ? Directory.GetFiles(Path.Combine(libPath, nearestFolder), "*.dll") : [];
    }

    /// <summary>
    /// Gets whether a package supports the current framework: each of its lib and ref folders that has framework
    /// folders has one for the current framework or a compatible one. A package without them supports every framework.
    /// </summary>
    /// <param name="packageStream">A seekable stream of the package, which stays open.</param>
    internal static bool SupportsCurrentFramework(Stream packageStream)
    {
        using var archive = new ZipArchive(packageStream, ZipArchiveMode.Read, leaveOpen: true);
        return archive.Entries
            .Select(entry => entry.FullName.Split('/'))
            .Where(segments => segments is ["lib" or "ref", _, _, ..])
            .GroupBy(segments => segments[0], segments => segments[1])
            .All(folders => GetNearestFrameworkFolder(folders.Distinct()) != null);
    }

    private static string? GetNearestFrameworkFolder(IEnumerable<string> folderNames)
    {
        var folders = folderNames.Select(folderName => (Name: folderName, Framework: NuGetFramework.Parse(folderName))).ToList();
        var nearest = new FrameworkReducer().GetNearest(CurrentFramework, folders.Select(folder => folder.Framework));
        return nearest != null ? folders.First(folder => folder.Framework.Equals(nearest)).Name : null;
    }

    /// <summary>
    /// Gets the cache path for a package. Returns null if not cached.
    /// </summary>
    public string? GetCachedPackagePath(string packageName, string packageVersion)
    {
        var packagePath = GetPackagePath(packageName, packageVersion);
        return Directory.Exists(packagePath) ? packagePath : null;
    }

    // Lower case like NuGet's global packages folder, because a package is named in the casing of the request, of a
    // dependency declaration or of its nuspec, and file systems can be case-sensitive.
    private string GetPackagePath(string packageName, string packageVersion)
        => Path.Combine(_cacheDirectory, packageName.ToLowerInvariant(), packageVersion.ToLowerInvariant());

    private string ExtractToCache(string packageName, string packageVersion, Stream stream)
    {
        var packagePath = GetPackagePath(packageName, packageVersion);
        if (Directory.Exists(packagePath))
        {
            return packagePath;
        }

        // Extracted beside the target and moved into place, so a concurrent or interrupted extraction never
        // exposes a partial package.
        var temporaryPath = $"{packagePath}.extracting-{Guid.NewGuid():N}";
        Directory.CreateDirectory(temporaryPath);
        try
        {
            ZipFile.ExtractToDirectory(stream, temporaryPath);
            MoveIntoPlace(temporaryPath, packagePath);
        }
        finally
        {
            // Best effort: failing here would mask the outcome of the extraction.
            try
            {
                if (Directory.Exists(temporaryPath))
                {
                    Directory.Delete(temporaryPath, recursive: true);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }

        return packagePath;
    }

    private static void MoveIntoPlace(string temporaryPath, string packagePath)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                Directory.Move(temporaryPath, packagePath);
                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                if (Directory.Exists(packagePath))
                {
                    // Another extraction of the same package completed first.
                    return;
                }

                if (attempt == MoveAttempts)
                {
                    throw;
                }

                // On Windows, virus scanners and indexers briefly hold freshly extracted files open, which
                // blocks renaming their folder.
                Thread.Sleep(attempt * 100);
            }
        }
    }
}
