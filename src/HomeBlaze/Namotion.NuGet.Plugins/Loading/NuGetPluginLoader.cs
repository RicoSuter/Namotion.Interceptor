using System.Reflection;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NuGet.Versioning;
using Namotion.NuGet.Plugins.Configuration;
using Namotion.NuGet.Plugins.Repository;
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
    private readonly INuGetPackageRepository _repository;
    private readonly SharedHostAssemblyRegistry _hostAssemblyRegistry;
    private readonly string? _ownedCacheDirectory;
    private readonly Lock _lock = new();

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

        var repositories = options.Feeds
            .Select(feed => (INuGetPackageRepository)new NuGetPackageRepository(feed, options.IncludePrerelease, _logger))
            .ToList();
        _repository = new CompositeNuGetPackageRepository(repositories);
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
    public async Task<NuGetPluginLoadResult> LoadPluginsAsync(
        IEnumerable<NuGetPluginReference> plugins,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var pluginList = plugins.ToList();
        var failures = new List<NuGetPluginFailure>();

        var hostResolver = _options.HostDependencies ?? new HostDependencyResolver([]);
        var classifier = new NuGetDependencyClassifier(
            hostResolver,
            _options.IsHostPackage,
            pluginList.Select(plugin => plugin.PackageName));

        var graphResolver = new DependencyGraphResolver(
            _options.Feeds, hostResolver, _options.IncludePrerelease, _logger);

        var pluginGraphs = await ResolvePluginGraphsAsync(
            pluginList, classifier, graphResolver, failures, cancellationToken);

        var hostFailures = ValidateHostCompatibility(pluginGraphs, hostResolver);
        failures.AddRange(hostFailures);
        RemoveFailedPlugins(pluginGraphs, hostFailures);

        var failureCountBeforeDownload = failures.Count;
        await DownloadPackagesAsync(pluginGraphs, failures, cancellationToken);
        RemoveFailedPlugins(pluginGraphs, failures.Skip(failureCountBeforeDownload));

        var pluginManifests = DiscoverHostSharedPackages(
            pluginGraphs, failures, pluginList, hostResolver);

        var (sharedPackageFailures, commonRanges) = ValidateExternalHostPackages(pluginGraphs, hostResolver);
        failures.AddRange(sharedPackageFailures);
        RemoveFailedPlugins(pluginGraphs, sharedPackageFailures);

        await LoadHostPackagesAsync(pluginGraphs, commonRanges, graphResolver, failures, cancellationToken);

        var loadedPlugins = LoadPluginAssemblies(
            pluginGraphs, failures, pluginManifests);

        return new NuGetPluginLoadResult(loadedPlugins, failures);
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
        List<NuGetPluginFailure> failures,
        CancellationToken cancellationToken)
    {
        var pluginGraphs = new List<ResolvedPluginGraph>();

        foreach (var request in pluginList)
        {
            try
            {
                var graph = await graphResolver.ResolveAsync(
                    request.PackageName, request.Version, cancellationToken);

                var flatDependencies = graphResolver.FlattenDependencies(graph);
                var classifications = classifier.ClassifyAll(flatDependencies);
                pluginGraphs.Add(new ResolvedPluginGraph(
                    request, flatDependencies, graphResolver.FlattenRequirements(graph, flatDependencies), classifications));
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
    /// Checks the version ranges plugins require of each external host package. A plugin fails when one of them excludes
    /// the version an earlier call loaded. The ranges of the other plugins must have a common subset; otherwise
    /// every plugin that requires the package fails, also when the ranges are all its own.
    /// Returns the failures and the common range of each package.
    /// </summary>
    private (List<NuGetPluginFailure> Failures, Dictionary<string, VersionRange> CommonRanges) ValidateExternalHostPackages(
        List<ResolvedPluginGraph> pluginGraphs,
        HostDependencyResolver hostResolver)
    {
        var failures = new List<NuGetPluginFailure>();

        var requirements = new Dictionary<string, List<(string PluginName, VersionRange Range)>>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in pluginGraphs)
        {
            var externalPackageNames = entry.Requirements.Keys
                .Where(packageName => IsExternalHostPackage(packageName, entry.Classifications, hostResolver))
                .ToList();

            var loadedVersionConflicts = externalPackageNames
                .SelectMany(packageName => _hostAssemblyRegistry.GetVersion(packageName) is { } loadedVersion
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

        var hostVersionResult = HostPackageVersionResolver.ResolveVersions(requirements);

        var conflictingPluginNames = hostVersionResult.Conflicts
            .SelectMany(conflict => conflict.PluginRanges.Select(range => range.PluginName))
            .Distinct(StringComparer.OrdinalIgnoreCase);

        foreach (var pluginName in conflictingPluginNames)
        {
            var pluginConflicts = hostVersionResult.Conflicts
                .Where(conflict =>
                    conflict.PluginRanges.Any(range => range.PluginName.Equals(pluginName, StringComparison.OrdinalIgnoreCase)))
                .ToList<NuGetPluginConflict>();

            failures.Add(CreateSharedPackageFailure(pluginName, pluginConflicts));
        }

        return (failures, hostVersionResult.ResolvedRanges);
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
        var conflictDescriptions = conflicts.Select(conflict => conflict is NuGetPluginHostConflict hostConflict
            ? $"{hostConflict.PackageName}: '{hostConflict.PluginName}' requires {hostConflict.RequiredVersion} but {hostConflict.HostVersion} is already loaded"
            : $"{conflict.PackageName}: incompatible ranges from {string.Join(", ", ((NuGetPluginRangeConflict)conflict).PluginRanges.Select(r => $"'{r.PluginName}' ({r.VersionRange})"))}");

        return new NuGetPluginFailure(
            pluginName,
            $"Host-shared package version conflicts: {string.Join("; ", conflictDescriptions)}",
            Conflicts: conflicts);
    }

    /// <summary>
    /// Downloads all required packages that are not already cached. Packages classified as host are skipped:
    /// the host contains them, or <see cref="LoadHostPackagesAsync"/> downloads the version that loads.
    /// </summary>
    private async Task DownloadPackagesAsync(
        List<ResolvedPluginGraph> pluginGraphs,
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

                    if (entry.Classifications[packageName] != NuGetDependencyClassification.Host)
                    {
                        await GetAssemblyPathsAsync(packageName, version, cancellationToken);
                    }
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
    /// Registers each external host package for the default assembly load context, so all plugins share it, in the
    /// version an earlier call loaded, or else the highest version within the common range that a plugin resolved
    /// or, when none did, that the feeds provide. Every plugin that requires the package is set to that version.
    /// </summary>
    private async Task LoadHostPackagesAsync(
        List<ResolvedPluginGraph> pluginGraphs,
        Dictionary<string, VersionRange> commonRanges,
        DependencyGraphResolver graphResolver,
        List<NuGetPluginFailure> failures,
        CancellationToken cancellationToken)
    {
        foreach (var (packageName, commonRange) in commonRanges)
        {
            var dependents = pluginGraphs.Where(entry => entry.Requirements.ContainsKey(packageName)).ToList();

            NuGetVersion? version;
            try
            {
                version = _hostAssemblyRegistry.GetVersion(packageName)
                    ?? dependents.Select(entry => entry.FlatDependencies[packageName]).Where(commonRange.Satisfies).Max()
                    ?? await graphResolver.ResolveVersionAsync(packageName, commonRange, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                _logger.LogError(exception, "Failed to resolve the host-shared package '{Package}'.", packageName);
                FailAll($"Dependency resolution failed: {exception.Message}", exception);
                continue;
            }

            if (version is null)
            {
                FailAll($"No version of the host-shared package '{packageName}' within {commonRange.ToNormalizedString()}, " +
                    "the range all plugins that require it accept, is available.");
                continue;
            }

            while (true)
            {
                // Only a version that is already registered can conflict; one from the common range satisfies every plugin.
                foreach (var entry in dependents.ToList())
                {
                    var conflicts = FindLoadedVersionConflicts(entry, packageName, version);
                    if (conflicts.Count > 0)
                    {
                        Fail(entry, CreateSharedPackageFailure(entry.Request.PackageName, conflicts));
                    }
                }

                if (dependents.Count == 0)
                {
                    break;
                }

                IReadOnlyList<string> assemblyPaths;
                try
                {
                    assemblyPaths = await GetAssemblyPathsAsync(packageName, version, cancellationToken);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    _logger.LogError(exception, "Failed to download the host-shared package '{Package}'.", packageName);
                    FailAll($"Download failed: {exception.Message}", exception);
                    break;
                }

                var registeredVersion = _hostAssemblyRegistry.AddPackage(packageName, version, assemblyPaths);
                if (registeredVersion == version)
                {
                    break;
                }

                // Another loader registered a different version since the version was selected.
                version = registeredVersion;
            }

            foreach (var entry in dependents)
            {
                entry.FlatDependencies[packageName] = version;
            }

            void FailAll(string reason, Exception? exception = null)
            {
                foreach (var entry in dependents.ToList())
                {
                    Fail(entry, new NuGetPluginFailure(entry.Request.PackageName, reason, Exception: exception));
                }
            }

            void Fail(ResolvedPluginGraph entry, NuGetPluginFailure failure)
            {
                failures.Add(failure);
                pluginGraphs.Remove(entry);
                dependents.Remove(entry);
            }
        }
    }

    /// <summary>
    /// Downloads and extracts a package unless it is cached, and returns its assembly paths.
    /// </summary>
    private async Task<IReadOnlyList<string>> GetAssemblyPathsAsync(
        string packageName, NuGetVersion version, CancellationToken cancellationToken)
    {
        var versionString = version.ToNormalizedString();
        var cachedPath = _extractor.GetCachedPackagePath(packageName, versionString);
        if (cachedPath != null)
        {
            return _extractor.GetAssemblyPaths(cachedPath);
        }

        await using var download = await _repository.DownloadPackageAsync(packageName, versionString, cancellationToken);
        return _extractor.ExtractAndGetAssemblyPaths(packageName, versionString, download.Stream);
    }

    /// <summary>
    /// Creates isolated assembly load contexts and loads plugin assemblies into them.
    /// Returns the list of successfully loaded plugins.
    /// </summary>
    private List<NuGetPlugin> LoadPluginAssemblies(
        List<ResolvedPluginGraph> pluginGraphs,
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

            PluginAssemblyLoadContext? loadContext = null;
            try
            {
                var hostAssemblyNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var privateAssemblyPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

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
                            var paths = _extractor.GetAssemblyPaths(cachedPath);
                            foreach (var path in paths)
                            {
                                hostAssemblyNames.Add(Path.GetFileNameWithoutExtension(path));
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

                loadContext = new PluginAssemblyLoadContext(
                    entry.Request.PackageName, hostAssemblyNames, privateAssemblyPaths);

                _logger.LogDebug("Plugin '{Plugin}': {HostCount} host assemblies, {PrivateCount} private assemblies.",
                    entry.Request.PackageName, hostAssemblyNames.Count, privateAssemblyPaths.Count);

                var assemblies = new List<Assembly>();
                List<string>? referenceProblems = _options.VerifyReferences ? [] : null;
                foreach (var (assemblyName, path) in privateAssemblyPaths)
                {
                    try
                    {
                        var assembly = loadContext.LoadFromAssemblyPath(path);
                        assemblies.Add(assembly);
                        _logger.LogDebug("Plugin '{Plugin}': Loaded assembly '{Assembly}' from '{Path}'.",
                            entry.Request.PackageName, assemblyName, path);
                    }
                    catch (Exception exception)
                    {
                        _logger.LogWarning(exception, "Failed to load assembly '{Assembly}' for plugin '{Plugin}'.",
                            assemblyName, entry.Request.PackageName);
                        referenceProblems?.Add($"Assembly '{assemblyName}' failed to load: {exception.Message}");
                    }
                }

                if (referenceProblems is not null)
                {
                    VerifyAssemblies(assemblies, referenceProblems);

                    if (referenceProblems.Count > 0)
                    {
                        loadContext.Unload();
                        loadContext = null;
                        // Assemblies of one plugin often share a missing dependency, which each of them reports.
                        var reason = PluginReferenceVerifier.CreateFailureReason(
                            referenceProblems.Distinct(StringComparer.Ordinal).ToList());
                        _logger.LogError("Plugin '{Plugin}' failed the reference verification. {Reason}",
                            entry.Request.PackageName, reason);
                        failures.Add(new NuGetPluginFailure(entry.Request.PackageName, reason));
                        continue;
                    }
                }

                var pluginVersion = entry.FlatDependencies.TryGetValue(entry.Request.PackageName, out var resolvedVersion)
                    ? resolvedVersion.ToNormalizedString()
                    : entry.Request.Version ?? "0.0.0";

                // Read nuspec and manifest
                var pluginCachedPath = _extractor.GetCachedPackagePath(entry.Request.PackageName, pluginVersion);
                NuGetPackageMetadata metadata = new();
                XDocument? nuspec = null;
                JsonElement? manifest = null;
                IReadOnlyList<NuGetPluginDependency> dependencyInfos = [];

                if (pluginCachedPath != null)
                {
                    var (nuspecMetadata, nuspecDoc) = NuspecReader.ReadFromExtractedPackage(pluginCachedPath);
                    metadata = nuspecMetadata;
                    nuspec = nuspecDoc;
                    pluginManifests.TryGetValue(entry.Request.PackageName, out manifest);

                    dependencyInfos = entry.FlatDependencies
                        .Select(kvp =>
                        {
                            var version = kvp.Value.ToNormalizedString();
                            var classification = entry.Classifications[kvp.Key];
                            return new NuGetPluginDependency
                            {
                                PackageName = kvp.Key,
                                Version = version,
                                Classification = classification,
                                PackageDirectory = classification == NuGetDependencyClassification.Host
                                    ? null
                                    : _extractor.GetCachedPackagePath(kvp.Key, version),
                            };
                        })
                        .ToList();
                }

                var loadedPlugin = new NuGetPlugin(
                    entry.Request.PackageName, pluginVersion, assemblies, loadContext,
                    metadata, nuspec, manifest, dependencyInfos, pluginCachedPath);
                loadedPlugins.Add(loadedPlugin);
                lock (_lock)
                {
                    _loadedPlugins.Add(loadedPlugin);
                }
                loadContext = null; // success -- ownership transferred to NuGetPlugin

                _logger.LogInformation("Plugin '{Plugin}' v{Version} loaded with {Count} assemblies.",
                    entry.Request.PackageName, pluginVersion, assemblies.Count);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                loadContext?.Unload();
                _logger.LogError(exception, "Failed to load plugin '{Plugin}'.", entry.Request.PackageName);
                failures.Add(new NuGetPluginFailure(entry.Request.PackageName,
                    $"Assembly load failed: {exception.Message}", Exception: exception));
            }
        }

        return loadedPlugins;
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
        Dictionary<string, NuGetVersion> FlatDependencies,
        Dictionary<string, List<VersionRange>> Requirements,
        Dictionary<string, NuGetDependencyClassification> Classifications);
}
