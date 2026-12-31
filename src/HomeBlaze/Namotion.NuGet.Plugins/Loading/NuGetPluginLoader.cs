using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NuGet.Versioning;
using Namotion.NuGet.Plugins.Configuration;
using Namotion.NuGet.Plugins.Resolution;

namespace Namotion.NuGet.Plugins.Loading;

/// <summary>
/// Main entry point for loading NuGet packages as plugins.
/// </summary>
public class NuGetPluginLoader : IDisposable
{
    private readonly NuGetPluginLoaderOptions _options;
    private readonly ILogger<NuGetPluginLoader> _logger;
    private readonly List<NuGetPlugin> _loadedPlugins = [];
    private readonly PackageExtractor _extractor;
    private readonly SharedHostAssemblyRegistry _hostAssemblyRegistry;
    private readonly string? _ownedCacheDirectory;
    private readonly Lock _lock = new();

    // Serializes the shared package phases of all load calls in the process, see LoadPluginsAsync.
    private static readonly SemaphoreSlim SharedPackageGate = new(1, 1);

    private bool _disposed;

    public NuGetPluginLoader(
        NuGetPluginLoaderOptions options,
        ILogger<NuGetPluginLoader>? logger = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _logger = logger ?? NullLogger<NuGetPluginLoader>.Instance;

        var cacheDirectory = options.CacheDirectory
            ?? Path.Combine(Path.GetTempPath(), "Namotion.NuGet.Plugins", Guid.NewGuid().ToString("N"));
        _ownedCacheDirectory = options.CacheDirectory == null ? cacheDirectory : null;
        _extractor = new PackageExtractor(cacheDirectory);
        _hostAssemblyRegistry = new SharedHostAssemblyRegistry();
    }

    /// <summary>
    /// Gets a snapshot of all currently loaded plugins.
    /// </summary>
    public IReadOnlyList<NuGetPlugin> LoadedPlugins
    {
        get
        {
            lock (_lock)
            {
                return _loadedPlugins.ToList().AsReadOnly();
            }
        }
    }

    /// <summary>
    /// Gets all types assignable to <typeparamref name="T"/> from all loaded plugins.
    /// </summary>
    public IEnumerable<Type> GetTypes<T>()
    {
        return LoadedPlugins.SelectMany(plugin => plugin.GetTypes<T>());
    }

    /// <summary>
    /// Gets all types matching the predicate from all loaded plugins.
    /// </summary>
    public IEnumerable<Type> GetTypes(Func<Type, bool> predicate)
    {
        return LoadedPlugins.SelectMany(plugin => plugin.GetTypes(predicate));
    }

    /// <summary>
    /// Resolves, downloads, validates, and loads the specified plugins and their transitive dependencies.
    /// </summary>
    /// <exception cref="ArgumentException">A plugin is requested more than once, ignoring casing.</exception>
    public async Task<NuGetPluginLoadResult> LoadPluginsAsync(
        IEnumerable<NuGetPluginReference> plugins,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var pluginList = plugins.ToList();
        var duplicateNames = pluginList
            .GroupBy(plugin => plugin.PackageName, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToList();
        if (duplicateNames.Count > 0)
        {
            throw new ArgumentException(
                $"A plugin can be requested only once per call, ignoring casing. Requested more than once: {string.Join(", ", duplicateNames)}.",
                nameof(plugins));
        }

        var failures = new List<NuGetPluginFailure>();

        var hostResolver = _options.HostDependencies ?? new HostDependencyResolver([]);
        var classifier = new NuGetDependencyClassifier(
            hostResolver,
            _options.IsHostPackage,
            pluginList.Select(plugin => plugin.PackageName));

        using var graphResolver = new DependencyGraphResolver(
            _options.Feeds, hostResolver, TrustedPlatformAssemblies.Current, _options.IncludePrerelease, _logger, cancellationToken);

        var pluginGraphs = await ResolvePluginGraphsAsync(pluginList, classifier, graphResolver, failures);

        var hostFailures = ValidateHostCompatibility(pluginGraphs, hostResolver);
        failures.AddRange(hostFailures);
        RemoveFailedPlugins(pluginGraphs, hostFailures);

        var failureCountBeforeDownload = failures.Count;
        await DownloadPackagesAsync(pluginGraphs, graphResolver, failures, cancellationToken);
        RemoveFailedPlugins(pluginGraphs, failures.Skip(failureCountBeforeDownload));

        var pluginManifests = DiscoverHostSharedPackages(
            pluginGraphs, failures, pluginList, hostResolver);

        var dependencyFailures = ValidateSharedPackageDependencies(pluginGraphs, hostResolver);
        failures.AddRange(dependencyFailures);
        RemoveFailedPlugins(pluginGraphs, dependencyFailures);

        // Calls with external host packages read, set and take back the registered versions from validation to the
        // release one at a time across all loaders, so they end as some serial order would. Loading the plugin
        // assemblies stays inside, because a version is only settled once its plugins have loaded. A call without
        // them only drops this loader's own registrations, which equals releasing before another call.
        var usesSharedPackages = pluginGraphs.Any(entry => GetExternalHostPackageNames(entry, hostResolver).Any());
        if (usesSharedPackages)
        {
            await SharedPackageGate.WaitAsync(cancellationToken);
        }

        List<NuGetPlugin> loadedPlugins;
        try
        {
            // Also releases the packages of plugins unloaded since the last call, before they are validated against.
            ReleaseUnusedHostPackages();

            var sharedPackageFailures = ValidateExternalHostPackages(pluginGraphs, hostResolver);
            failures.AddRange(sharedPackageFailures);
            RemoveFailedPlugins(pluginGraphs, sharedPackageFailures);

            pluginGraphs = await LoadHostPackagesAsync(pluginGraphs, hostResolver, graphResolver, failures);

            loadedPlugins = LoadPluginAssemblies(pluginGraphs, hostResolver, failures, pluginManifests);
        }
        finally
        {
            try
            {
                ReleaseUnusedHostPackages();
            }
            finally
            {
                if (usesSharedPackages)
                {
                    SharedPackageGate.Release();
                }
            }
        }

        return new NuGetPluginLoadResult(loadedPlugins, failures);
    }

    /// <summary>
    /// Releases this loader's registrations of the external host packages that none of its loaded plugins requires.
    /// </summary>
    private void ReleaseUnusedHostPackages()
    {
        _hostAssemblyRegistry.ReleaseUnusedPackages(LoadedPlugins
            .SelectMany(plugin => plugin.Dependencies)
            .Where(dependency => dependency.Classification == NuGetDependencyClassification.Host)
            .Select(dependency => dependency.PackageName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase));
    }

    private static void RemoveFailedPlugins(List<ResolvedPluginGraph> pluginGraphs, IEnumerable<NuGetPluginFailure> failures)
    {
        var failedNames = failures.Select(failure => failure.PackageName).ToHashSet(StringComparer.Ordinal);
        pluginGraphs.RemoveAll(graph => failedNames.Contains(graph.Request.PackageName));
    }

    /// <summary>
    /// Resolves each plugin's full dependency graph and classifies every dependency.
    /// </summary>
    private async Task<List<ResolvedPluginGraph>> ResolvePluginGraphsAsync(
        List<NuGetPluginReference> pluginList,
        NuGetDependencyClassifier classifier,
        DependencyGraphResolver graphResolver,
        List<NuGetPluginFailure> failures)
    {
        var pluginGraphs = new List<ResolvedPluginGraph>();

        foreach (var request in pluginList)
        {
            try
            {
                var packages = await graphResolver.ResolveAsync(request.PackageName, request.Version);

                var flatDependencies = DependencyGraphResolver.FlattenDependencies(packages);
                var classifications = classifier.ClassifyAll(flatDependencies);
                pluginGraphs.Add(new ResolvedPluginGraph(
                    request, packages, flatDependencies, DependencyGraphResolver.FlattenRequirements(packages), classifications));
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                _logger.LogError(exception, "Failed to resolve dependencies for plugin '{Plugin}'.", request.PackageName);
                failures.Add(new NuGetPluginFailure(request.PackageName,
                    $"Dependency resolution failed: {exception.Message}", Exception: exception));
            }
        }

        return pluginGraphs;
    }

    /// <summary>
    /// Checks the minimum version each plugin requires of the packages in the host's dependency map
    /// against the host's version. Returns a failure per plugin with conflicts.
    /// </summary>
    private static List<NuGetPluginFailure> ValidateHostCompatibility(
        List<ResolvedPluginGraph> pluginGraphs,
        HostDependencyResolver hostResolver)
    {
        var failures = new List<NuGetPluginFailure>();

        foreach (var entry in pluginGraphs)
        {
            var minimumVersions = new Dictionary<string, NuGetVersion>(StringComparer.OrdinalIgnoreCase);
            foreach (var (packageName, ranges) in entry.Requirements)
            {
                if (!hostResolver.Contains(packageName))
                {
                    continue;
                }

                foreach (var range in ranges)
                {
                    if (range.MinVersion != null &&
                        (!minimumVersions.TryGetValue(packageName, out var existing) || range.MinVersion > existing))
                    {
                        minimumVersions[packageName] = range.MinVersion;
                    }
                }
            }

            var conflicts = NuGetVersionCompatibility.FindConflicts(minimumVersions, hostResolver, entry.Request.PackageName);
            if (conflicts.Count > 0)
            {
                failures.Add(new NuGetPluginFailure(
                    entry.Request.PackageName,
                    $"Host version conflicts: {string.Join(", ", conflicts.Select(conflict => $"{conflict.PackageName} requires {conflict.RequiredVersion} but host has {conflict.HostVersion}"))}",
                    Conflicts: conflicts));
            }
        }

        return failures;
    }

    /// <summary>
    /// Fails each plugin in which an external host package depends on a package that the host does not provide
    /// and that is not host-shared itself, because the shared assembly in the default context could not resolve it.
    /// </summary>
    private static List<NuGetPluginFailure> ValidateSharedPackageDependencies(
        List<ResolvedPluginGraph> pluginGraphs,
        HostDependencyResolver hostResolver)
    {
        var failures = new List<NuGetPluginFailure>();

        foreach (var entry in pluginGraphs)
        {
            var problems = new List<string>();
            foreach (var package in entry.Packages.Where(package => IsExternalHostPackage(package.PackageName, entry.Classifications, hostResolver)))
            {
                // Resolution skips host-provided packages, so a dependency without classification is in the host.
                foreach (var (dependencyId, _) in package.Requirements)
                {
                    if (entry.Classifications.TryGetValue(dependencyId, out var classification) &&
                        classification != NuGetDependencyClassification.Host)
                    {
                        problems.Add(
                            $"The host-shared package '{package.PackageName}' depends on '{dependencyId}', which the host does not provide " +
                            $"and which is not host-shared; declare '{dependencyId}' host-shared too.");
                    }
                }
            }

            if (problems.Count > 0)
            {
                failures.Add(new NuGetPluginFailure(entry.Request.PackageName, string.Join(" ", problems.Distinct(StringComparer.Ordinal))));
            }
        }

        return failures;
    }

    /// <summary>
    /// Checks the version ranges plugins require of each external host package. A plugin fails when one of them excludes
    /// the version an earlier call loaded. The ranges of the other plugins must have a common subset; otherwise
    /// every plugin that requires the package fails, also when the ranges are all its own.
    /// </summary>
    private List<NuGetPluginFailure> ValidateExternalHostPackages(
        List<ResolvedPluginGraph> pluginGraphs,
        HostDependencyResolver hostResolver)
    {
        var failures = new List<NuGetPluginFailure>();

        var requirements = new Dictionary<string, List<(string PluginName, VersionRange Range)>>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in pluginGraphs)
        {
            var externalPackageNames = GetExternalHostPackageNames(entry, hostResolver).ToList();

            var loadedVersionConflicts = externalPackageNames
                .SelectMany(packageName => _hostAssemblyRegistry.GetPackage(packageName)?.Version is { } loadedVersion
                    ? FindLoadedVersionConflicts(entry, packageName, loadedVersion)
                    : [])
                .ToList();

            if (loadedVersionConflicts.Count > 0)
            {
                failures.Add(CreateSharedPackageFailure(entry.Request.PackageName, loadedVersionConflicts));
                continue;
            }

            foreach (var packageName in externalPackageNames)
            {
                if (!requirements.TryGetValue(packageName, out var pluginRanges))
                {
                    pluginRanges = [];
                    requirements[packageName] = pluginRanges;
                }

                pluginRanges.AddRange(entry.Requirements[packageName].Select(range => (entry.Request.PackageName, range)));
            }
        }

        var rangeConflicts = HostPackageVersionResolver.FindConflicts(requirements);

        var conflictingPluginNames = rangeConflicts
            .SelectMany(conflict => conflict.PluginRanges.Select(range => range.PluginName))
            .Distinct(StringComparer.OrdinalIgnoreCase);

        foreach (var pluginName in conflictingPluginNames)
        {
            var pluginConflicts = rangeConflicts
                .Where(conflict =>
                    conflict.PluginRanges.Any(range => range.PluginName.Equals(pluginName, StringComparison.OrdinalIgnoreCase)))
                .ToList<NuGetPluginConflict>();

            failures.Add(CreateSharedPackageFailure(pluginName, pluginConflicts));
        }

        return failures;
    }

    /// <summary>
    /// Returns a conflict for each range a plugin requires of an external host package that excludes the loaded version.
    /// </summary>
    private static List<NuGetPluginConflict> FindLoadedVersionConflicts(
        ResolvedPluginGraph entry, string packageName, NuGetVersion loadedVersion)
    {
        return entry.Requirements[packageName]
            .Where(range => !range.Satisfies(loadedVersion))
            .Select(NuGetPluginConflict (range) => new NuGetPluginHostConflict(
                packageName, range.ToNormalizedString(), loadedVersion.ToNormalizedString(), entry.Request.PackageName))
            .ToList();
    }

    private static NuGetPluginFailure CreateSharedPackageFailure(string pluginName, List<NuGetPluginConflict> conflicts)
    {
        var conflictDescriptions = conflicts.Select(conflict => conflict switch
        {
            NuGetPluginHostConflict hostConflict =>
                $"{hostConflict.PackageName}: '{hostConflict.PluginName}' requires {hostConflict.RequiredVersion} but {hostConflict.HostVersion} is already loaded",
            NuGetPluginRangeConflict rangeConflict =>
                $"{rangeConflict.PackageName}: incompatible ranges from {string.Join(", ", rangeConflict.PluginRanges.Select(r => $"'{r.PluginName}' ({r.VersionRange})"))}",
            _ => throw new ArgumentException($"Unexpected conflict type {conflict.GetType().Name}.", nameof(conflicts)),
        });

        return new NuGetPluginFailure(
            pluginName,
            $"Host-shared package version conflicts: {string.Join("; ", conflictDescriptions)}",
            Conflicts: conflicts);
    }

    /// <summary>
    /// Downloads all resolved packages that are not already cached, also the versions of external host packages the
    /// plugins resolved, so the version that loads is usually cached before the shared package gate.
    /// </summary>
    private async Task DownloadPackagesAsync(
        List<ResolvedPluginGraph> pluginGraphs,
        DependencyGraphResolver graphResolver,
        List<NuGetPluginFailure> failures,
        CancellationToken cancellationToken)
    {
        foreach (var entry in pluginGraphs)
        {
            try
            {
                foreach (var (packageName, version) in entry.FlatDependencies)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await GetAssemblyPathsAsync(graphResolver, packageName, version);
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                _logger.LogError(exception, "Failed to download packages for plugin '{Plugin}'.", entry.Request.PackageName);
                failures.Add(new NuGetPluginFailure(entry.Request.PackageName,
                    $"Download failed: {exception.Message}", Exception: exception));
            }
        }
    }

    /// <summary>
    /// Discovers host-shared packages from plugin manifests (plugin.json) and assembly attributes,
    /// then re-classifies dependencies accordingly. Returns the collected plugin manifests.
    /// </summary>
    private Dictionary<string, JsonElement?> DiscoverHostSharedPackages(
        List<ResolvedPluginGraph> pluginGraphs,
        List<NuGetPluginFailure> failures,
        List<NuGetPluginReference> pluginList,
        HostDependencyResolver hostResolver)
    {
        var discoveredHostShared = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pluginManifests = new Dictionary<string, JsonElement?>(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in pluginGraphs)
        {
            if (failures.Any(failure => failure.PackageName == entry.Request.PackageName))
            {
                continue;
            }

            // Read plugin.json from the plugin's own extracted package
            var pluginVersionString = entry.FlatDependencies[entry.Request.PackageName].ToNormalizedString();
            var pluginPath = _extractor.GetCachedPackagePath(entry.Request.PackageName, pluginVersionString);
            if (pluginPath != null)
            {
                var manifest = PluginManifestReader.Read(pluginPath);
                pluginManifests[entry.Request.PackageName] = manifest;

                foreach (var hostDep in PluginManifestReader.GetHostDependencies(manifest))
                {
                    discoveredHostShared.Add(hostDep);
                }
            }

            // Scan dependency DLLs for HostPackage attribute (only if host identifier is configured)
            if (_options.HostIdentifier != null)
            {
                foreach (var (packageName, version) in entry.FlatDependencies)
                {
                    if (packageName == entry.Request.PackageName)
                    {
                        continue;
                    }

                    var depPath = _extractor.GetCachedPackagePath(packageName, version.ToNormalizedString());
                    if (depPath != null)
                    {
                        var hostIdentifier = HostSharedAttributeScanner.GetHostIdentifierFromPackage(depPath);
                        if (hostIdentifier != null &&
                            string.Equals(hostIdentifier, _options.HostIdentifier, StringComparison.OrdinalIgnoreCase))
                        {
                            discoveredHostShared.Add(packageName);
                        }
                    }
                }
            }
        }

        // Re-classify with discovered host-shared packages
        if (discoveredHostShared.Count > 0)
        {
            var updatedClassifier = new NuGetDependencyClassifier(
                hostResolver, _options.IsHostPackage,
                pluginList.Select(plugin => plugin.PackageName), discoveredHostShared);

            for (var i = 0; i < pluginGraphs.Count; i++)
            {
                var entry = pluginGraphs[i];
                var newClassifications = updatedClassifier.ClassifyAll(entry.FlatDependencies);
                pluginGraphs[i] = entry with { Classifications = newClassifications };
            }
        }

        return pluginManifests;
    }

    /// <summary>
    /// Registers the external host packages of the remaining plugins for the default assembly load context in the versions
    /// <see cref="SelectHostPackages"/> selects, and returns the graphs of these plugins with those versions. When a
    /// plugin cannot use them or their download fails, it fails and the selection starts over without it.
    /// </summary>
    private async Task<List<ResolvedPluginGraph>> LoadHostPackagesAsync(
        List<ResolvedPluginGraph> pluginGraphs,
        HostDependencyResolver hostResolver,
        DependencyGraphResolver graphResolver,
        List<NuGetPluginFailure> failures)
    {
        while (true)
        {
            // The ranges a selected version declares are already met: a plugin that resolved it requires them too, and a
            // loaded version was selected with its dependencies, unless by a loader with other host dependencies.
            var selectedPackages = SelectHostPackages(pluginGraphs, hostResolver, failures);
            var selectedGraphs = pluginGraphs.Select(entry => UseHostPackages(entry, selectedPackages, hostResolver)).ToList();

            var dependencyFailures = ValidateSharedPackageDependencies(selectedGraphs, hostResolver);
            failures.AddRange(dependencyFailures);
            RemoveFailedPlugins(selectedGraphs, dependencyFailures);

            var hostPackages = selectedGraphs
                .SelectMany(entry => entry.Packages.Where(package => IsExternalHostPackage(package.PackageName, entry.Classifications, hostResolver)))
                .DistinctBy(package => package.PackageName, StringComparer.OrdinalIgnoreCase)
                .ToList();
            var downloadedPackages = new List<(DependencyNode Package, IReadOnlyList<string> AssemblyPaths)>();

            // Only a version another loader registered from another cache is not cached yet.
            foreach (var package in hostPackages)
            {
                try
                {
                    downloadedPackages.Add((package, await GetAssemblyPathsAsync(graphResolver, package.PackageName, package.Version)));
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    _logger.LogError(exception, "Failed to download the host-shared package '{Package}'.", package.PackageName);
                    FailDependents(selectedGraphs, package.PackageName, failures, $"Download failed: {exception.Message}", exception);
                }
            }

            if (selectedGraphs.Count == pluginGraphs.Count)
            {
                foreach (var (package, assemblyPaths) in downloadedPackages)
                {
                    _hostAssemblyRegistry.AddPackage(package, assemblyPaths);
                }

                return selectedGraphs;
            }

            RemoveFailedPlugins(pluginGraphs, failures);
        }
    }

    /// <summary>
    /// Selects one version of each external host package of the remaining plugins: the one an earlier call loaded, or
    /// else the highest version that one of these plugins resolved within the common range of all of them. The plugins
    /// that require any package without such a version fail, and the selection starts over without them, so none of them
    /// narrows the range of another package.
    /// </summary>
    private Dictionary<string, DependencyNode> SelectHostPackages(
        List<ResolvedPluginGraph> pluginGraphs,
        HostDependencyResolver hostResolver,
        List<NuGetPluginFailure> failures)
    {
        while (true)
        {
            var selectedPackages = new Dictionary<string, DependencyNode>(StringComparer.OrdinalIgnoreCase);
            var unavailablePackages = new List<(string PackageName, VersionRange CommonRange)>();
            var packageNames = pluginGraphs
                .SelectMany(entry => GetExternalHostPackageNames(entry, hostResolver))
                .Distinct(StringComparer.OrdinalIgnoreCase);

            foreach (var packageName in packageNames)
            {
                var dependents = pluginGraphs.Where(entry => entry.Requirements.ContainsKey(packageName)).ToList();
                var commonRange = VersionRange.CommonSubSet(dependents.SelectMany(entry => entry.Requirements[packageName]));
                var package = _hostAssemblyRegistry.GetPackage(packageName)
                    ?? dependents
                        .SelectMany(entry => entry.Packages)
                        .Where(package => package.PackageName.Equals(packageName, StringComparison.OrdinalIgnoreCase) && commonRange.Satisfies(package.Version))
                        .MaxBy(package => package.Version);

                if (package is null)
                {
                    unavailablePackages.Add((packageName, commonRange));
                }
                else
                {
                    selectedPackages[packageName] = package;
                }
            }

            if (unavailablePackages.Count == 0)
            {
                return selectedPackages;
            }

            // All packages of a round fail their dependents together, so the failed plugins do not depend on order.
            foreach (var (packageName, commonRange) in unavailablePackages)
            {
                FailDependents(pluginGraphs, packageName, failures,
                    $"No version of the host-shared package '{packageName}' within {commonRange.ToNormalizedString()}, " +
                    "the range all plugins that require it accept, is available.");
            }
        }
    }

    /// <summary>
    /// Returns the graph with the external host packages the plugin needs at their selected versions: the ones its other
    /// packages require and, from there, the ones each selected version declares.
    /// </summary>
    private ResolvedPluginGraph UseHostPackages(
        ResolvedPluginGraph entry,
        Dictionary<string, DependencyNode> selectedPackages,
        HostDependencyResolver hostResolver)
    {
        var packages = entry.Packages
            .Where(package => !IsExternalHostPackage(package.PackageName, entry.Classifications, hostResolver))
            .ToList();
        var flatDependencies = DependencyGraphResolver.FlattenDependencies(packages);
        var classifications = new Dictionary<string, NuGetDependencyClassification>(entry.Classifications, StringComparer.OrdinalIgnoreCase);

        // The list grows while it is walked, so the dependencies of the added packages are added too.
        for (var i = 0; i < packages.Count; i++)
        {
            foreach (var (packageId, _) in packages[i].Requirements)
            {
                // A dependency of a version an earlier call loaded can be missing in the graphs of this call.
                var package = selectedPackages.GetValueOrDefault(packageId) ?? _hostAssemblyRegistry.GetPackage(packageId);
                if (package != null && !hostResolver.Contains(packageId) && flatDependencies.TryAdd(package.PackageName, package.Version))
                {
                    packages.Add(package);
                    classifications[packageId] = NuGetDependencyClassification.Host;
                }
            }
        }

        return entry with
        {
            Packages = packages,
            FlatDependencies = flatDependencies,
            Requirements = DependencyGraphResolver.FlattenRequirements(packages),
            Classifications = classifications,
        };
    }

    private static void FailDependents(
        List<ResolvedPluginGraph> pluginGraphs,
        string packageName,
        List<NuGetPluginFailure> failures,
        string reason,
        Exception? exception = null)
    {
        foreach (var entry in pluginGraphs.Where(entry => entry.Requirements.ContainsKey(packageName)).ToList())
        {
            failures.Add(new NuGetPluginFailure(entry.Request.PackageName, reason, Exception: exception));
            pluginGraphs.Remove(entry);
        }
    }

    private static IEnumerable<string> GetExternalHostPackageNames(ResolvedPluginGraph entry, HostDependencyResolver hostResolver)
    {
        return entry.Requirements.Keys.Where(packageName => IsExternalHostPackage(packageName, entry.Classifications, hostResolver));
    }

    /// <summary>
    /// Downloads and extracts a package unless it is cached, and returns its assembly paths.
    /// </summary>
    private async Task<IReadOnlyList<string>> GetAssemblyPathsAsync(
        DependencyGraphResolver graphResolver, string packageName, NuGetVersion version)
    {
        var versionString = version.ToNormalizedString();
        var cachedPath = _extractor.GetCachedPackagePath(packageName, versionString);
        if (cachedPath != null)
        {
            return _extractor.GetAssemblyPaths(cachedPath);
        }

        await using var packageStream = await graphResolver.DownloadPackageAsync(packageName, version);
        return _extractor.ExtractAndGetAssemblyPaths(packageName, versionString, packageStream);
    }

    /// <summary>
    /// Creates isolated assembly load contexts and loads plugin assemblies into them.
    /// Returns the list of successfully loaded plugins.
    /// </summary>
    private List<NuGetPlugin> LoadPluginAssemblies(
        List<ResolvedPluginGraph> pluginGraphs,
        HostDependencyResolver hostResolver,
        List<NuGetPluginFailure> failures,
        Dictionary<string, JsonElement?> pluginManifests)
    {
        var loadedPlugins = new List<NuGetPlugin>();

        foreach (var entry in pluginGraphs)
        {
            if (failures.Any(failure => failure.PackageName == entry.Request.PackageName))
            {
                continue; // Skip failed plugins
            }

            // Taken before the loop below reclassifies the packages of framework assemblies as host packages.
            var sharedPackageNames = GetExternalHostPackageNames(entry, hostResolver).ToHashSet(StringComparer.OrdinalIgnoreCase);

            PluginAssemblyLoadContext? loadContext = null;
            try
            {
                var hostAssemblyNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var privateAssemblyPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var sharedAssemblyNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (var (packageName, version) in entry.FlatDependencies)
                {
                    var classification = entry.Classifications[packageName];
                    var versionString = version.ToNormalizedString();
                    var cachedPath = _extractor.GetCachedPackagePath(packageName, versionString);

                    if (classification == NuGetDependencyClassification.Host)
                    {
                        // Collect host assembly names so the ALC falls back
                        if (cachedPath != null)
                        {
                            foreach (var path in _extractor.GetAssemblyPaths(cachedPath))
                            {
                                var assemblyName = Path.GetFileNameWithoutExtension(path);
                                hostAssemblyNames.Add(assemblyName);
                                if (sharedPackageNames.Contains(packageName) && !TrustedPlatformAssemblies.Current.Contains(assemblyName))
                                {
                                    sharedAssemblyNames.Add(assemblyName);
                                }
                            }
                        }
                        else
                        {
                            // Already in host - use the assembly name directly
                            hostAssemblyNames.Add(packageName);
                        }
                    }
                    else if (cachedPath != null)
                    {
                        // Plugin or plugin-private: map assembly names to paths
                        var paths = _extractor.GetAssemblyPaths(cachedPath);
                        foreach (var path in paths)
                        {
                            var assemblyName = Path.GetFileNameWithoutExtension(path);
                            if (TrustedPlatformAssemblies.Current.Contains(assemblyName))
                            {
                                // Resolution skips only packages named after a shared framework assembly; this
                                // covers the whole list, including the host application's own assemblies.
                                hostAssemblyNames.Add(assemblyName);
                                entry.Classifications[packageName] = NuGetDependencyClassification.Host;
                                _logger.LogDebug("Assembly '{Assembly}' from plugin '{Plugin}' already in default context, reclassifying as host.",
                                    assemblyName, entry.Request.PackageName);
                            }
                            else
                            {
                                privateAssemblyPaths[assemblyName] = path;
                            }
                        }
                    }
                }

                if (_options.VerifyReferences &&
                    VerifyPlugin(entry.Request.PackageName, hostAssemblyNames, privateAssemblyPaths, sharedAssemblyNames) is { Count: > 0 } problems)
                {
                    var reason = PluginReferenceVerifier.CreateFailureReason(problems);
                    _logger.LogError("Plugin '{Plugin}' failed the reference verification. {Reason}",
                        entry.Request.PackageName, reason);
                    failures.Add(new NuGetPluginFailure(entry.Request.PackageName, reason));
                    continue;
                }

                loadContext = new PluginAssemblyLoadContext(
                    entry.Request.PackageName, hostAssemblyNames, privateAssemblyPaths);

                _logger.LogDebug("Plugin '{Plugin}': {HostCount} host assemblies, {PrivateCount} private assemblies.",
                    entry.Request.PackageName, hostAssemblyNames.Count, privateAssemblyPaths.Count);

                var assemblies = LoadAssemblies(loadContext, privateAssemblyPaths, entry.Request.PackageName, _logger, problems: null);

                var pluginVersion = entry.FlatDependencies.TryGetValue(entry.Request.PackageName, out var resolvedVersion)
                    ? resolvedVersion.ToNormalizedString()
                    : entry.Request.Version ?? "0.0.0";

                // Read nuspec and manifest
                var pluginCachedPath = _extractor.GetCachedPackagePath(entry.Request.PackageName, pluginVersion);
                NuGetPackageMetadata metadata = new();
                XDocument? nuspec = null;
                JsonElement? manifest = null;

                if (pluginCachedPath != null)
                {
                    var (nuspecMetadata, nuspecDoc) = NuspecReader.ReadFromExtractedPackage(pluginCachedPath);
                    metadata = nuspecMetadata;
                    nuspec = nuspecDoc;
                    pluginManifests.TryGetValue(entry.Request.PackageName, out manifest);
                }

                // Always listed: the release of unused shared packages relies on the host dependencies of loaded plugins.
                var dependencyInfos = entry.FlatDependencies
                    .Select(kvp =>
                    {
                        var version = kvp.Value.ToNormalizedString();
                        var classification = entry.Classifications[kvp.Key];
                        return new NuGetPluginDependency
                        {
                            PackageName = kvp.Key,
                            Version = version,
                            Classification = classification,
                            PackageDirectory = classification != NuGetDependencyClassification.Host || sharedPackageNames.Contains(kvp.Key)
                                ? _extractor.GetCachedPackagePath(kvp.Key, version)
                                : null,
                        };
                    })
                    .ToList();

                // Last, and not for a disposed loader, which discards the plugin below.
                var sharedAssemblies = _disposed ? [] : LoadSharedAssemblies(sharedAssemblyNames, entry.Request.PackageName);

                var loadedPlugin = new NuGetPlugin(
                    entry.Request.PackageName, pluginVersion, assemblies, sharedAssemblies, loadContext,
                    metadata, nuspec, manifest, dependencyInfos, pluginCachedPath);
                lock (_lock)
                {
                    // Dispose sets the flag before it clears the list under this lock, so no plugin is added after.
                    if (_disposed)
                    {
                        loadedPlugin.Dispose();
                        throw new ObjectDisposedException(GetType().FullName);
                    }

                    _loadedPlugins.Add(loadedPlugin);
                }
                loadedPlugins.Add(loadedPlugin);
                loadContext = null; // success -- ownership transferred to NuGetPlugin

                _logger.LogInformation("Plugin '{Plugin}' v{Version} loaded with {Count} assemblies.",
                    entry.Request.PackageName, pluginVersion, assemblies.Count);
            }
            catch (Exception exception) when (exception is not OperationCanceledException && !(exception is ObjectDisposedException && _disposed))
            {
                loadContext?.Unload();
                _logger.LogError(exception, "Failed to load plugin '{Plugin}'.", entry.Request.PackageName);
                failures.Add(new NuGetPluginFailure(entry.Request.PackageName,
                    $"Assembly load failed: {exception.Message}", Exception: exception));
            }
        }

        return loadedPlugins;
    }

    /// <summary>
    /// Loads the shared assemblies into the default context, which keeps their version until the process exits. A file
    /// that is no managed assembly, such as a native library, is skipped; any other load failure propagates, so the
    /// plugin fails instead of running without the assembly's types.
    /// </summary>
    private List<Assembly> LoadSharedAssemblies(HashSet<string> sharedAssemblyNames, string pluginName)
    {
        // Eagerly, so their types exist before the plugin is used. By name, so the registry's Resolving
        // handler loads the file the verification checked. That holds because outside the shared package gate, a
        // registered shared package is already loaded into the default context, so this load must stay inside the gate.
        var assemblies = new List<Assembly>();
        foreach (var assemblyName in sharedAssemblyNames)
        {
            try
            {
                assemblies.Add(AssemblyLoadContext.Default.LoadFromAssemblyName(new AssemblyName(assemblyName)));
            }
            catch (BadImageFormatException exception)
            {
                _logger.LogWarning(exception, "Skipped the file of shared assembly '{Assembly}' for plugin '{Plugin}', which is no managed assembly.",
                    assemblyName, pluginName);
            }
        }

        return assemblies;
    }

    /// <summary>
    /// Loads and verifies the plugin's private assemblies and copies of its shared assemblies that the default context has
    /// not loaded yet in a throwaway context.
    /// </summary>
    /// <returns>The distinct problems, empty when everything resolves.</returns>
    private List<string> VerifyPlugin(
        string pluginName,
        HashSet<string> hostAssemblyNames,
        Dictionary<string, string> privateAssemblyPaths,
        HashSet<string> sharedAssemblyNames)
    {
        // Each resolves to the build the plugin binds to, which may come from another loader's cache: a loaded one through
        // the default context, another to a copy of the file the registry's Resolving handler loads. Within the shared
        // package gate, no other load call loads or registers one meanwhile.
        var loadedAssemblyNames = AssemblyLoadContext.Default.Assemblies
            .Select(assembly => assembly.GetName().Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var assemblyPaths = new Dictionary<string, string>(privateAssemblyPaths, StringComparer.OrdinalIgnoreCase);
        var verificationHostAssemblyNames = new HashSet<string>(hostAssemblyNames, StringComparer.OrdinalIgnoreCase);
        foreach (var assemblyName in sharedAssemblyNames)
        {
            if (!loadedAssemblyNames.Contains(assemblyName) && _hostAssemblyRegistry.GetAssemblyPath(assemblyName) is { } path)
            {
                assemblyPaths[assemblyName] = path;
                verificationHostAssemblyNames.Remove(assemblyName);
            }
        }

        var verificationContext = new PluginAssemblyLoadContext(pluginName + " (verification)", verificationHostAssemblyNames, assemblyPaths);
        try
        {
            var problems = new List<string>();
            var assemblies = LoadAssemblies(verificationContext, assemblyPaths, pluginName, NullLogger.Instance, problems);
            VerifyAssemblies(assemblies, problems);

            // Assemblies of one plugin often share a missing dependency, which each of them reports.
            return problems.Distinct(StringComparer.Ordinal).ToList();
        }
        finally
        {
            verificationContext.Unload();
        }
    }

    /// <summary>
    /// Loads each assembly; one that fails to load is logged and skipped, and added to the problems when given.
    /// </summary>
    private static List<Assembly> LoadAssemblies(
        AssemblyLoadContext context,
        Dictionary<string, string> assemblyPaths,
        string pluginName,
        ILogger logger,
        List<string>? problems)
    {
        var assemblies = new List<Assembly>();
        foreach (var (assemblyName, path) in assemblyPaths)
        {
            try
            {
                assemblies.Add(context.LoadFromAssemblyPath(path));
                logger.LogDebug("Plugin '{Plugin}': Loaded assembly '{Assembly}' from '{Path}'.", pluginName, assemblyName, path);
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Failed to load assembly '{Assembly}' for plugin '{Plugin}'.", assemblyName, pluginName);
                problems?.Add($"Assembly '{assemblyName}' failed to load: {exception.Message}");
            }
        }

        return assemblies;
    }

    private static void VerifyAssemblies(List<Assembly> assemblies, List<string> problems)
    {
        foreach (var assembly in assemblies)
        {
            try
            {
                problems.AddRange(PluginReferenceVerifier.Verify(assembly));
            }
            catch (Exception exception)
            {
                problems.Add($"Assembly '{assembly.GetName().Name}' could not be verified: {exception.Message}");
            }
        }
    }

    /// <summary>
    /// Unloads the specified plugin. Returns true if the plugin was found and unloaded.
    /// </summary>
    public bool UnloadPlugin(NuGetPlugin plugin)
    {
        lock (_lock)
        {
            if (_loadedPlugins.Remove(plugin))
            {
                plugin.Dispose();
                return true;
            }
            return false;
        }
    }

    private static bool IsExternalHostPackage(
        string packageName,
        Dictionary<string, NuGetDependencyClassification> classifications,
        HostDependencyResolver hostResolver)
    {
        return classifications.TryGetValue(packageName, out var classification)
            && classification == NuGetDependencyClassification.Host
            && !hostResolver.Contains(packageName);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;

            _hostAssemblyRegistry.Dispose();

            lock (_lock)
            {
                foreach (var plugin in _loadedPlugins)
                {
                    plugin.Dispose();
                }
                _loadedPlugins.Clear();
            }

            if (_ownedCacheDirectory != null && Directory.Exists(_ownedCacheDirectory))
            {
                try
                {
                    Directory.Delete(_ownedCacheDirectory, recursive: true);
                }
                catch (Exception exception)
                {
                    _logger.LogWarning(exception, "Failed to clean up temporary cache directory '{CacheDirectory}'.", _ownedCacheDirectory);
                }
            }
        }
    }

    /// <summary>
    /// Holds the resolved dependency graph and classifications for a single plugin request.
    /// <see cref="Requirements"/> maps each package the graph requires, also the skipped ones, to the declared version ranges.
    /// </summary>
    private record ResolvedPluginGraph(
        NuGetPluginReference Request,
        List<DependencyNode> Packages,
        Dictionary<string, NuGetVersion> FlatDependencies,
        Dictionary<string, List<VersionRange>> Requirements,
        Dictionary<string, NuGetDependencyClassification> Classifications);
}
