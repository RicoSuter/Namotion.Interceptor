using Microsoft.Extensions.Logging;
using NuGet.Configuration;
using NuGet.DependencyResolver;
using NuGet.LibraryModel;
using NuGet.Protocol.Core.Types;
using NuGet.RuntimeModel;
using NuGet.Versioning;
using Namotion.NuGet.Plugins.Configuration;
using Namotion.NuGet.Plugins.Loading;

namespace Namotion.NuGet.Plugins.Resolution;

/// <summary>
/// Resolves the dependency graphs of the plugins of one load call with NuGet's restore algorithm, and downloads their packages.
/// </summary>
internal sealed class DependencyGraphResolver : IDisposable
{
    private readonly SourceCacheContext _cacheContext = new();
    private readonly FeedDependencyProvider _feeds;
    private readonly HostDependencyResolver _hostDependencies;
    private readonly bool _includePrerelease;
    private readonly RemoteWalkContext _walkContext;
    private readonly TrustedPlatformAssemblies _trustedPlatformAssemblies;
    private readonly CancellationToken _cancellationToken;

    /// <param name="feeds">The feeds in trust order: the first feed with a version that counts decides.</param>
    /// <param name="hostDependencies">The packages the host provides; with the shared framework packages, they resolve without a lookup.</param>
    /// <param name="trustedPlatformAssemblies">The assemblies the default load context resolves.</param>
    /// <param name="includePrerelease">Whether the latest version of a package can be a pre-release.</param>
    /// <param name="logger">The logger that receives the messages NuGet logs.</param>
    /// <param name="cancellationToken">Cancels the resolutions and downloads of this instance.</param>
    public DependencyGraphResolver(
        IReadOnlyList<NuGetFeed> feeds,
        HostDependencyResolver hostDependencies,
        TrustedPlatformAssemblies trustedPlatformAssemblies,
        bool includePrerelease,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        _feeds = new FeedDependencyProvider(feeds, _cacheContext, logger, cancellationToken);
        _hostDependencies = hostDependencies;
        _trustedPlatformAssemblies = trustedPlatformAssemblies;
        _includePrerelease = includePrerelease;
        _cancellationToken = cancellationToken;
        _walkContext = new RemoteWalkContext(
            _cacheContext, PackageSourceMapping.GetPackageSourceMapping(NullSettings.Instance), new ErrorRecordingLogger(logger));
        _walkContext.RemoteLibraryProviders.Add(_feeds);
        _walkContext.ProjectLibraryProviders.Add(new HostPackageProvider(hostDependencies, trustedPlatformAssemblies));
    }

    /// <summary>
    /// Resolves the dependency graph of a package as NuGet's restore does, with the packages the host provides as leaves
    /// that are not part of the result. Fails with NuGet's dependency paths on a cycle (NU1108), a version conflict (NU1107),
    /// requests the algorithm cannot decide between (NU1106) or a downgrade of a package (NU1605), and fails when a
    /// package of the result is missing, has no lib or ref folder compatible with the target framework or requires a
    /// newer major or minor version than a shared framework assembly of the host. Throws
    /// <see cref="OperationCanceledException"/> when the load call is canceled.
    /// </summary>
    /// <param name="packageName">The NuGet package identifier.</param>
    /// <param name="version">The version to resolve, or null for the latest listed version that supports the target framework.</param>
    /// <returns>The packages of the result, each once, the requested package first.</returns>
    internal Task<List<DependencyNode>> ResolveAsync(string packageName, string? version)
        => ThrowCanceledAsync(() => ResolveCoreAsync(packageName, version));

    /// <summary>
    /// Downloads a package from the first feed that has the version, through the cache that resolution filled. Throws
    /// <see cref="OperationCanceledException"/> when the load call is canceled.
    /// </summary>
    /// <returns>A seekable stream of the package, which the caller disposes.</returns>
    internal Task<Stream> DownloadPackageAsync(string packageName, NuGetVersion version)
        => ThrowCanceledAsync(() => _feeds.DownloadPackageAsync(packageName, version));

    /// <summary>
    /// Maps each package name to its resolved version.
    /// </summary>
    internal static Dictionary<string, NuGetVersion> FlattenDependencies(List<DependencyNode> packages)
        => packages.ToDictionary(package => package.PackageName, package => package.Version, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Collects the version ranges the packages require of each package, including the packages the host provides.
    /// </summary>
    internal static Dictionary<string, List<VersionRange>> FlattenRequirements(List<DependencyNode> packages)
    {
        return packages
            .SelectMany(package => package.Requirements)
            .GroupBy(requirement => requirement.PackageId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Select(requirement => requirement.VersionRange).ToList(), StringComparer.OrdinalIgnoreCase);
    }

    public void Dispose() => _cacheContext.Dispose();

    private async Task<T> ThrowCanceledAsync<T>(Func<Task<T>> action)
    {
        try
        {
            return await action();
        }
        catch (Exception exception) when (exception is not OperationCanceledException && _cancellationToken.IsCancellationRequested)
        {
            // NuGet reports a canceled request as a protocol error or a missing package once its retries end.
            throw new OperationCanceledException(exception.Message, exception, _cancellationToken);
        }
    }

    private async Task<List<DependencyNode>> ResolveCoreAsync(string packageName, string? version)
    {
        var rootVersion = version != null
            ? NuGetVersion.Parse(version)
            : await _feeds.FindLatestVersionAsync(packageName, _includePrerelease) ?? throw new PackageNotFoundException(packageName, null);

        var graph = await new RemoteDependencyWalker(_walkContext).WalkAsync(
            new LibraryRange(packageName, new VersionRange(rootVersion, true, rootVersion, true), LibraryDependencyTarget.Package),
            PackageExtractor.CurrentFramework, runtimeIdentifier: null, RuntimeGraph.Empty, recursive: true);
        if (graph.Item.Key.Type == LibraryType.Unresolved)
        {
            throw new PackageNotFoundException(packageName, rootVersion.ToNormalizedString());
        }

        var analysis = graph.Analyze();

        // Analyze leaves disputed versions undecided when each lies beneath a disputed version of the other's id.
        // Every accepted node of an id has the same version.
        var undecidedNodes = new List<GraphNode<RemoteResolveResult>>();
        var acceptedNodes = new List<GraphNode<RemoteResolveResult>>();
        var acceptedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        graph.ForEach(node =>
        {
            if (node.Disposition == Disposition.Acceptable)
            {
                undecidedNodes.Add(node);
            }
            else if (node.Disposition == Disposition.Accepted && acceptedIds.Add(node.Item.Key.Name))
            {
                acceptedNodes.Add(node);
            }
        });

        var problems = new List<string>();
        problems.AddRange(analysis.Cycles.Select(cycle => $"Cycle detected (NU1108): {cycle.GetPath()}."));
        problems.AddRange(undecidedNodes
            .GroupBy(node => node.GetId(), StringComparer.OrdinalIgnoreCase)
            .Select(group =>
                $"Unable to satisfy conflicting requests for {group.Key} (NU1106): " +
                $"{string.Join(" and ", group.Select(node => node.GetPathWithLastRange()))}."));
        problems.AddRange(analysis.VersionConflicts.Select(conflict =>
            $"Version conflict detected for {conflict.Selected.GetId()} (NU1107): " +
            $"{conflict.Selected.GetPathWithLastRange()} and {conflict.Conflicting.GetPathWithLastRange()}."));
        // A downgraded host package is checked by its major and minor version like any range required of it.
        problems.AddRange(analysis.Downgrades
            .Where(downgrade => downgrade.DowngradedTo.Item.Key.Type == LibraryType.Package)
            .Select(downgrade =>
                $"Detected package downgrade (NU1605): {downgrade.DowngradedTo.GetId()} from {downgrade.DowngradedFrom.GetVersionRange().MinVersion?.ToNormalizedString()} " +
                $"to {downgrade.DowngradedTo.GetVersionOrDefault().ToNormalizedString()}: " +
                $"{downgrade.DowngradedFrom.GetPathWithLastRange()} and {downgrade.DowngradedTo.GetPathWithLastRange()}."));
        problems.AddRange(acceptedNodes
            .Where(node => node.Item.Key.Type == LibraryType.Unresolved)
            .Select(node => $"The package '{node.Item.Key.Name}' could not be found: {node.GetPathWithLastRange()}."));

        var packages = acceptedNodes
            .Where(node => node.Item.Key.Type == LibraryType.Package)
            .Select(node => new DependencyNode(
                node.Item.Key.Name,
                node.Item.Key.Version,
                node.Item.Data.Dependencies.Select(dependency => (dependency.Name, dependency.LibraryRange.VersionRange ?? VersionRange.All)).ToList()))
            .ToList();
        foreach (var package in packages)
        {
            if (!await _feeds.SupportsFrameworkAsync(package.PackageName, package.Version))
            {
                problems.Add(
                    $"The package '{package.PackageName}' {package.Version.ToNormalizedString()} has no lib or ref folder compatible with " +
                    $"{PackageExtractor.CurrentFramework.GetShortFolderName()}.");
            }
        }

        foreach (var (packageId, ranges) in FlattenRequirements(packages))
        {
            if (!_hostDependencies.Contains(packageId) &&
                _trustedPlatformAssemblies.TryGetFrameworkVersion(packageId, out var availableVersion))
            {
                problems.AddRange(ranges
                    .Where(range => range.MinVersion is { } requiredVersion &&
                        !NuGetVersionCompatibility.IsCompatible(requiredVersion, new NuGetVersion(availableVersion.Major, availableVersion.Minor, 0)))
                    .Select(range =>
                        $"The package '{packageId}' is required in version {range.MinVersion!.ToNormalizedString()}, " +
                        $"but the host provides its assembly in version {availableVersion}."));
            }
        }

        if (problems.Count > 0)
        {
            throw new InvalidOperationException(string.Join(" ", problems.Distinct(StringComparer.Ordinal)));
        }

        return packages;
    }
}
