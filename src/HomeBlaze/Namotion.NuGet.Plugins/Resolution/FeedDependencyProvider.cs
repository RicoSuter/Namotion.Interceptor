using System.Collections.Concurrent;
using NuGet.Common;
using NuGet.Configuration;
using NuGet.DependencyResolver;
using NuGet.Frameworks;
using NuGet.LibraryModel;
using NuGet.Packaging;
using NuGet.Packaging.Core;
using NuGet.Protocol;
using NuGet.Protocol.Core.Types;
using NuGet.Versioning;
using Namotion.NuGet.Plugins.Configuration;
using PackageExtractor = Namotion.NuGet.Plugins.Loading.PackageExtractor;

namespace Namotion.NuGet.Plugins.Resolution;

/// <summary>
/// Finds packages for NuGet's dependency walker on the feeds in feed order: the first feed with a version that
/// satisfies the range decides, and its lowest such version as NuGet chooses it resolves. Feed errors propagate.
/// Safe for concurrent use.
/// </summary>
internal sealed class FeedDependencyProvider : IRemoteDependencyProvider
{
    private readonly (NuGetFeed Feed, SourceRepository Repository, Lazy<Task<FindPackageByIdResource>> Resource)[] _feeds;
    private readonly SourceCacheContext _cacheContext;
    private readonly Microsoft.Extensions.Logging.ILogger _logger;
    private readonly CancellationToken _cancellationToken;
    private readonly ConcurrentDictionary<PackageIdentity, bool> _frameworkSupport = new();

    /// <param name="feeds">The feeds in trust order.</param>
    /// <param name="cacheContext">The cache context of the walk, which every request of this instance uses.</param>
    /// <param name="logger">The logger that receives the messages NuGet logs.</param>
    /// <param name="cancellationToken">Cancels every feed request of this instance.</param>
    public FeedDependencyProvider(
        IReadOnlyList<NuGetFeed> feeds, SourceCacheContext cacheContext, Microsoft.Extensions.Logging.ILogger logger, CancellationToken cancellationToken)
    {
        // The walker passes CancellationToken.None to the provider methods, so the caller's token is captured instead.
        _feeds = feeds
            .Select(feed =>
            {
                var repository = feed.CreateSourceRepository();
                return (feed, repository, new Lazy<Task<FindPackageByIdResource>>(
                    () => repository.GetResourceAsync<FindPackageByIdResource>(cancellationToken)));
            })
            .ToArray();
        _cacheContext = cacheContext;
        _logger = logger;
        _cancellationToken = cancellationToken;
    }

    // With a single provider, this only keeps the walker from reading Source, which it does for an HTTP provider when a package is missing.
    public bool IsHttp => false;

    // Only restore's install step reads these; the walker does not.
    public PackageSource Source => throw new NotSupportedException();

    public SourceRepository SourceRepository => throw new NotSupportedException();

    /// <summary>
    /// Gets the highest listed version of a package, stable unless pre-releases are included, that supports the target
    /// framework, on the first feed that has one.
    /// </summary>
    public async Task<NuGetVersion?> FindLatestVersionAsync(string packageName, bool includePrerelease)
    {
        foreach (var (feed, repository, _) in _feeds)
        {
            var packages = await ListAsync(feed, packageName, async errorLogger =>
            {
                var metadataResource = await repository.GetResourceAsync<PackageMetadataResource>(_cancellationToken);
                return await metadataResource.GetMetadataAsync(
                    packageName, includePrerelease, includeUnlisted: false, _cacheContext, errorLogger, _cancellationToken);
            });
            foreach (var version in packages.Select(package => package.Identity.Version).OrderDescending())
            {
                if (await SupportsFrameworkAsync(packageName, version))
                {
                    return version;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Gets whether the package supports the target framework as <see cref="PackageExtractor.SupportsCurrentFramework"/> defines it.
    /// </summary>
    public async Task<bool> SupportsFrameworkAsync(string packageName, NuGetVersion version)
    {
        var identity = new PackageIdentity(packageName, version);
        if (!_frameworkSupport.TryGetValue(identity, out var supportsFramework))
        {
            await using var package = await DownloadPackageAsync(packageName, version);
            supportsFramework = PackageExtractor.SupportsCurrentFramework(package);
            _frameworkSupport.TryAdd(identity, supportsFramework);
        }

        return supportsFramework;
    }

    public async Task<LibraryIdentity> FindLibraryAsync(
        LibraryRange libraryRange, NuGetFramework targetFramework, SourceCacheContext cacheContext, ILogger logger, CancellationToken cancellationToken)
    {
        var match = await FindAsync(libraryRange.Name, libraryRange.VersionRange ?? VersionRange.All);
        return match is null ? null! : new LibraryIdentity(libraryRange.Name, match.Value.Version, LibraryType.Package);
    }

    public async Task<LibraryDependencyInfo> GetDependenciesAsync(
        LibraryIdentity libraryIdentity, NuGetFramework targetFramework, SourceCacheContext cacheContext, ILogger logger, CancellationToken cancellationToken)
    {
        var dependencyInfo = await ReadAsync(libraryIdentity.Name, libraryIdentity.Version, (resource, errorLogger) =>
            resource.GetDependencyInfoAsync(libraryIdentity.Name, libraryIdentity.Version, _cacheContext, errorLogger, _cancellationToken));
        var dependencyGroup = NuGetFrameworkUtility.GetNearest(dependencyInfo.DependencyGroups, targetFramework, group => group.TargetFramework);
        return LibraryDependencyInfo.Create(
            new LibraryIdentity(dependencyInfo.PackageIdentity.Id, dependencyInfo.PackageIdentity.Version, LibraryType.Package),
            targetFramework,
            (dependencyGroup?.Packages ?? []).Select(PackagingUtility.GetLibraryDependencyFromNuspec));
    }

    /// <summary>
    /// Downloads the package from the first feed that has the version, which serves it from the cache when the walker read it.
    /// </summary>
    /// <returns>A seekable stream of the package, which the caller disposes.</returns>
    public async Task<Stream> DownloadPackageAsync(string packageName, NuGetVersion version)
    {
        // Unbuffered, because the copy and the zip reader use buffers of their own.
        var stream = new FileStream(
            Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()),
            FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, bufferSize: 0, FileOptions.DeleteOnClose);
        try
        {
            await ReadAsync(packageName, version, async (resource, errorLogger) =>
                await resource.CopyNupkgToStreamAsync(packageName, version, stream, _cacheContext, errorLogger, _cancellationToken) ? stream : null);
            stream.Position = 0;
            return stream;
        }
        catch
        {
            await stream.DisposeAsync();
            throw;
        }
    }

    public Task<IPackageDownloader> GetPackageDownloaderAsync(
        PackageIdentity packageIdentity, SourceCacheContext cacheContext, ILogger logger, CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public Task<IEnumerable<NuGetVersion>> GetAllVersionsAsync(
        string id, SourceCacheContext cacheContext, ILogger logger, CancellationToken token)
        => throw new NotSupportedException();

    private async Task<(NuGetFeed Feed, FindPackageByIdResource Resource, NuGetVersion Version)?> FindAsync(string packageName, VersionRange range)
    {
        foreach (var (feed, _, lazyResource) in _feeds)
        {
            var (resource, versions) = await ListAsync(feed, packageName, async errorLogger =>
            {
                var resource = await lazyResource.Value;
                return (resource, await resource.GetAllVersionsAsync(packageName, _cacheContext, errorLogger, _cancellationToken));
            });
            if (range.FindBestMatch(versions) is { } version)
            {
                return (feed, resource, version);
            }
        }

        return null;
    }

    private async Task<T> ListAsync<T>(NuGetFeed feed, string packageName, Func<ErrorRecordingLogger, Task<T>> list)
    {
        var errorLogger = new ErrorRecordingLogger(_logger);
        try
        {
            return await list(errorLogger);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw new InvalidOperationException(
                $"The feed '{feed.Name}' failed to list the package '{packageName}': {errorLogger.GetCause(exception)}", exception);
        }
    }

    /// <summary>
    /// Reads a package version from the first feed that has it. NuGet logs the cause of a failed read after its retries
    /// instead of throwing it, so the failure names the feed, the exception and the logged errors.
    /// </summary>
    private async Task<T> ReadAsync<T>(string packageName, NuGetVersion version, Func<FindPackageByIdResource, ILogger, Task<T?>> read)
        where T : class
    {
        var (feed, resource, _) = await FindAsync(packageName, new VersionRange(version, true, version, true))
            ?? throw new PackageNotFoundException(packageName, version.ToNormalizedString());
        var errorLogger = new ErrorRecordingLogger(_logger);
        Exception? exception = null;
        try
        {
            if (await read(resource, errorLogger) is { } result)
            {
                return result;
            }
        }
        catch (PackageNotFoundProtocolException)
        {
            // The feed lists the version, so the cause of this failure is in the logged errors.
        }
        catch (Exception readException) when (readException is not OperationCanceledException)
        {
            exception = readException;
        }

        throw new InvalidOperationException(
            $"The feed '{feed.Name}' lists the package '{packageName}' {version.ToNormalizedString()}, but it could not be read: {errorLogger.GetCause(exception)}",
            exception);
    }
}
