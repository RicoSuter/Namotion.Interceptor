using System.ComponentModel;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Plugins.Models;
using HomeBlaze.Plugins.StaticAssets;
using HomeBlaze.Services;
using HomeBlaze.Storage.Abstractions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Parent;
using Namotion.NuGet.Plugins;
using Namotion.NuGet.Plugins.Configuration;
using Namotion.NuGet.Plugins.Loading;

namespace HomeBlaze.Plugins;

/// <summary>
/// Loads NuGet packages as plugins and adds their assemblies to the <see cref="TypeProvider"/>.
/// Which configuration changes take effect immediately is described in the plugin design document (Changing Plugins).
/// </summary>
[Category("System")]
[Description("Loads plugins from NuGet feeds")]
[DisplayName("NuGet plugin provider")]
[SubjectIcon("Extension")]
[InterceptorSubject]
public partial class NuGetPluginProvider : BackgroundService, IConfigurable, ITitleProvider, IIconProvider
{
    private const int MaximumShownSkippedTypes = 5;

    private readonly TypeProvider _typeProvider;
    private readonly PluginStaticAssets _staticAssets;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger<NuGetPluginProvider> _logger;
    private readonly SemaphoreSlim _loadLock = new(1, 1);

    // Used under _loadLock.
    private readonly PluginRestartTracker _restartTracker = new();

    // Disposed only while none of its plugins is loaded: disposing it unloads plugin assemblies that live subjects use.
    private NuGetPluginLoader? _loader;

    // Replaced by StartAsync after a stop and never disposed, because a caller may still use its Token. Operations
    // link against it because ExecuteAsync may not have run yet.
    private CancellationTokenSource _stoppingCts = new();

    public NuGetPluginProvider(TypeProvider typeProvider, PluginStaticAssets staticAssets, ILoggerFactory loggerFactory)
    {
        _typeProvider = typeProvider;
        _staticAssets = staticAssets;
        _loggerFactory = loggerFactory;
        _logger = loggerFactory.CreateLogger<NuGetPluginProvider>();

        Plugins = [];
        Feeds = [];
        HostPackages = [];
        HostIdentifier = null;
        CacheDirectory = null;
        LoadedPlugins = new Dictionary<string, Plugin>(StringComparer.OrdinalIgnoreCase);
        IsRestartRequired = false;
    }

    public string? Title => "Plugins";

    public string? IconName => "Extension";

    [Derived]
    public string? IconColor =>
        IsRestartRequired || LoadedPlugins.Values.Any(plugin => plugin.Status == ServiceStatus.Error) ? "Warning" :
        LoadedPlugins.Values.Any(plugin => plugin.Status == ServiceStatus.Starting) ? "Default" :
        "Success";

    [Configuration]
    public partial PluginEntry[] Plugins { get; set; }

    // Reset: plugins must not be requested from feeds that the configuration no longer lists.
    [Configuration(ResetWhenUnreadable = true)]
    public partial PluginFeedEntry[] Feeds { get; set; }

    [Configuration]
    public partial string[] HostPackages { get; set; }

    [Configuration]
    public partial string? HostIdentifier { get; set; }

    /// <summary>
    /// Folder for downloaded packages. Relative paths resolve against the data directory; empty means <c>Plugins/Cache</c>.
    /// </summary>
    [Configuration]
    public partial string? CacheDirectory { get; set; }

    [State]
    public partial Dictionary<string, Plugin> LoadedPlugins { get; internal set; }

    /// <summary>
    /// Whether a configuration change only takes effect after a restart.
    /// </summary>
    [State]
    public partial bool IsRestartRequired { get; internal set; }

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        return ReconcileAndLogAsync(stoppingToken);
    }

    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref _stoppingCts).IsCancellationRequested)
        {
            Volatile.Write(ref _stoppingCts, new CancellationTokenSource());
        }

        // Taken before base.StartAsync while the hosted service start still defers startup, so startup cannot
        // complete in between, and before the reconcile adds types, so storages defer their upgrade in time.
        var startupDeferral = ((IInterceptorSubject)this).Context.DeferStartupCompletion();
        try
        {
            await base.StartAsync(cancellationToken);
        }
        catch
        {
            startupDeferral.Dispose();
            throw;
        }

        // Bound to this start's ExecuteAsync, so an earlier start's ExecuteAsync ending late cannot release it.
        StartupGate.ReleaseWhenCompleted(startupDeferral, ExecuteTask!, _logger);
    }

    public override Task StopAsync(CancellationToken cancellationToken)
    {
        Volatile.Read(ref _stoppingCts).Cancel();
        return base.StopAsync(cancellationToken);
    }

    /// <summary>
    /// Starts reconciling the plugins with the configuration in the background and returns without waiting for it.
    /// </summary>
    public Task ApplyConfigurationAsync(CancellationToken cancellationToken)
    {
        // Callers await this while processing file changes, which a package download must not hold up.
        var stoppingToken = StoppingToken;
        _ = Task.Run(() => ReconcileAndLogAsync(stoppingToken), CancellationToken.None);
        return Task.CompletedTask;
    }

    /// <exception cref="InvalidOperationException">The package is configured and did not fail to load, or the feeds cannot be used.</exception>
    [Operation(
        Title = "Add Plugin",
        RequiresConfirmation = true,
        Description = "Loads a package from the feeds and saves it in the configuration. Replaces the entry of a plugin that failed to load.")]
    public async Task AddPluginAsync(string packageName, string version, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packageName);
        ArgumentException.ThrowIfNullOrWhiteSpace(version);

        // Linked so a download already running when the host stops is canceled rather than outliving it.
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, StoppingToken);
        await ReconcileAsync(linkedCts.Token, updatePlugins: plugins =>
        {
            // Before the entry is saved, which would also replace a value of the feeds that could not be read.
            ThrowIfFeedsAreUnusable(CreateLoaderOptions(DataDirectory).Feeds);

            if (plugins.Any(plugin => IsPackage(plugin, packageName)))
            {
                if (LoadedPlugins.GetValueOrDefault(packageName)?.Status != ServiceStatus.Error)
                {
                    throw new InvalidOperationException($"Plugin '{packageName}' is already configured.");
                }

                // Forgotten, so that it is loaded like a new one, also in the same version.
                LoadedPlugins = LoadedPlugins
                    .Where(plugin => !string.Equals(plugin.Key, packageName, StringComparison.OrdinalIgnoreCase))
                    .ToDictionary(StringComparer.OrdinalIgnoreCase);
            }

            return [.. plugins.Where(plugin => !IsPackage(plugin, packageName)), new PluginEntry { PackageName = packageName, Version = version }];
        });

        await SaveConfigurationAsync(linkedCts.Token);
    }

    [Operation(Title = "Retry Failed Plugins")]
    public async Task RetryAsync(CancellationToken cancellationToken)
    {
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, StoppingToken);
        await ReconcileAsync(linkedCts.Token, retryFailed: true);
    }

    [Operation(
        Title = "Clear Cache",
        Icon = "DeleteSweep",
        RequiresConfirmation = true,
        Description = "Deletes the unpacked plugin packages at the next start, so a rebuilt package with the same version is loaded again.")]
    public void ClearCache()
    {
        var options = CreateLoaderOptions(DataDirectory);
        ThrowIfCacheIsFeedFolder(options);
        PluginCacheMarker.Request(options.CacheDirectory!);
    }

    internal async Task RemovePluginAsync(string packageName)
    {
        var stoppingToken = StoppingToken;
        await ReconcileAsync(stoppingToken, updatePlugins: plugins => plugins
            .Where(plugin => !IsPackage(plugin, packageName))
            .ToArray());

        await SaveConfigurationAsync(stoppingToken);
    }

    private CancellationToken StoppingToken => Volatile.Read(ref _stoppingCts).Token;

    private string? DataDirectory => ((IInterceptorSubject)this).Context.TryGetService<IDataDirectoryProvider>()?.DataDirectory;

    /// <summary>
    /// Brings the loaded plugins in line with the configuration: loads new entries (and failed ones when
    /// <paramref name="retryFailed"/> is set) and marks changes that need a restart.
    /// </summary>
    /// <param name="cancellationToken">Cancels waiting for and loading packages.</param>
    /// <param name="retryFailed">Whether plugins that failed to load are loaded again.</param>
    /// <param name="updatePlugins">Replaces <see cref="Plugins"/> under the load lock before reconciling.</param>
    internal async Task ReconcileAsync(
        CancellationToken cancellationToken,
        bool retryFailed = false,
        Func<PluginEntry[], PluginEntry[]>? updatePlugins = null)
    {
        await _loadLock.WaitAsync(cancellationToken);
        try
        {
            if (updatePlugins is not null)
            {
                Plugins = updatePlugins(Plugins);
            }

            // Read before the feeds, which an edit of the file sets first: whoever sees an added plugin then sees the new
            // feeds as well, and never requests it from feeds that are no longer listed.
            var configured = GetConfiguredPlugins();
            var options = CreateLoaderOptions(DataDirectory);

            var isRestartRequired = false;
            if (_loader is null || _loader.LoadedPlugins.Count == 0)
            {
                if (_restartTracker.HaveSettingsChanged(options, HostPackages))
                {
                    // The new settings are the likely fix for plugins that failed with the old ones.
                    retryFailed = true;
                    _loader?.Dispose();
                    _loader = null;
                }

                _restartTracker.CaptureSettings(options, HostPackages);
            }
            else
            {
                isRestartRequired = _restartTracker.HaveSettingsChanged(options, HostPackages);
            }

            var plugins = new Dictionary<string, Plugin>(LoadedPlugins, StringComparer.OrdinalIgnoreCase);

            foreach (var (packageName, plugin) in plugins.ToList())
            {
                var isRemoved = !configured.TryGetValue(packageName, out var entry);
                if (plugin.Status == ServiceStatus.Error)
                {
                    // None of a failed plugin's types are registered, so dropping or changing it needs no restart.
                    if (isRemoved)
                    {
                        plugins.Remove(packageName);
                    }

                    continue;
                }

                plugin.StatusMessage = _restartTracker.GetStatusMessage(packageName, entry, out var isPluginRestartRequired);
                plugin.IsRestartRequired = isPluginRestartRequired;
                isRestartRequired |= isPluginRestartRequired;
            }

            var entriesToLoad = configured.Values
                .Where(entry =>
                    !plugins.TryGetValue(entry.PackageName, out var plugin) ||
                    plugin.Status == ServiceStatus.Error && (retryFailed || !_restartTracker.IsRequestedVersion(entry)))
                .ToList();

            if (entriesToLoad.Count > 0)
            {
                var previousPlugins = LoadedPlugins;
                var loadingPlugins = new Dictionary<string, Plugin>(plugins, StringComparer.OrdinalIgnoreCase);
                foreach (var entry in entriesToLoad)
                {
                    loadingPlugins[entry.PackageName] = Plugin.CreateStarting(this, entry);
                }

                LoadedPlugins = loadingPlugins;
                try
                {
                    await LoadAsync(entriesToLoad, plugins, options, cancellationToken);
                }
                catch
                {
                    // Canceled: a plugin left as starting would count as loaded for the next reconcile.
                    LoadedPlugins = previousPlugins;
                    throw;
                }
            }

            LoadedPlugins = plugins;
            IsRestartRequired = isRestartRequired;
        }
        finally
        {
            _loadLock.Release();
        }
    }

    internal NuGetPluginLoaderOptions CreateLoaderOptions(string? dataDirectory)
    {
        // A feed without a URL is kept without one, so that loading fails and a correction counts as a changed setting.
        var feeds = new List<NuGetFeed>();
        foreach (var feed in Feeds ?? [])
        {
            var url = string.IsNullOrWhiteSpace(feed?.Url) ? string.Empty : NuGetPluginPaths.ResolveFeedUrl(feed.Url, dataDirectory);
            feeds.Add(new NuGetFeed(feed?.Name ?? url, url, feed?.ApiKey));
        }

        var hostPackages = HostPackages;
        return new NuGetPluginLoaderOptions
        {
            Feeds = feeds,
            IsHostPackage = hostPackages.Length > 0
                ? name => NuGetPackageNameMatcher.IsMatchAny(name, hostPackages)
                : null,
            CacheDirectory = NuGetPluginPaths.ResolveCacheDirectory(CacheDirectory, dataDirectory),
            HostIdentifier = HostIdentifier,
            VerifyReferences = true,
        };
    }

    // Hand-edited JSON can hold entries that System.Text.Json fills with null; each is skipped on its own, so the
    // other entries still load.
    private Dictionary<string, PluginEntry> GetConfiguredPlugins()
    {
        var configured = new Dictionary<string, PluginEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in Plugins)
        {
            if (string.IsNullOrWhiteSpace(entry?.PackageName))
            {
                _logger.LogError("A plugin entry without a package name is ignored.");
            }
            else if (!configured.TryAdd(entry.PackageName, entry))
            {
                _logger.LogWarning(
                    "Plugin '{Plugin}' is configured more than once, so its entry with version {Version} is ignored.",
                    entry.PackageName, entry.Version);
            }
        }

        return configured;
    }

    private async Task LoadAsync(
        List<PluginEntry> entries, Dictionary<string, Plugin> plugins, NuGetPluginLoaderOptions options, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Loading {Count} plugins...", entries.Count);

        NuGetPluginLoadResult result;
        try
        {
            ThrowIfFeedsAreUnusable(options.Feeds);

            if (_loader is null)
            {
                ThrowIfCacheIsFeedFolder(options);
                PluginCacheMarker.ClearIfRequested(options.CacheDirectory!, _logger);

                options.HostDependencies = HostDependencyResolver.FromDepsJson();
                _loader = new NuGetPluginLoader(options, _loggerFactory.CreateLogger<NuGetPluginLoader>());
            }
            else if (_restartTracker.HaveFeedsChanged(options))
            {
                // The loader still has the old feeds, on which the package may be one of somebody else.
                throw new InvalidOperationException("The changed feeds take effect after a restart, and this plugin is loaded then.");
            }

            // Only now: a plugin that was refused for its feeds above was not attempted, so the next reconcile tries again.
            foreach (var entry in entries)
            {
                _restartTracker.RecordLoadAttempt(entry);
            }

            result = await _loader.LoadPluginsAsync(
                entries.Select(entry => new NuGetPluginReference(entry.PackageName, entry.Version)),
                cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogError(exception, "Plugin loading failed.");
            foreach (var entry in entries)
            {
                SetFailedPlugin(plugins, entry, exception.Message);
            }

            return;
        }

        foreach (var loadedPlugin in result.LoadedPlugins)
        {
            // Before the types, so a component of the plugin that renders as soon as its type is added finds its files.
            var staticAssetHandle = AddStaticAssets(loadedPlugin, out var staticAssetsMessage);
            var plugin = RegisterTypes(loadedPlugin);
            plugins[loadedPlugin.PackageName] = plugin;
            if (plugin.Status == ServiceStatus.Running)
            {
                if (staticAssetsMessage is not null)
                {
                    plugin.StatusMessage = plugin.StatusMessage is null ? staticAssetsMessage : $"{plugin.StatusMessage} {staticAssetsMessage}";
                }

                _restartTracker.RecordLoaded(loadedPlugin.PackageName, plugin.StatusMessage);
            }
            else
            {
                // None of its types are registered, so unloading lets a retry load it again cleanly. The handle first,
                // because it serves files of the plugin.
                staticAssetHandle?.Dispose();
                _loader!.UnloadPlugin(loadedPlugin);
                _restartTracker.RecordFailed(loadedPlugin.PackageName);
            }
        }

        foreach (var failure in result.Failures)
        {
            _logger.LogError("Plugin '{Plugin}' failed to load: {Reason}", failure.PackageName, failure.Reason);
            SetFailedPlugin(plugins, entries.First(entry => IsPackage(entry, failure.PackageName)), failure.Reason);
        }

        _logger.LogInformation("Plugin loading complete: {Loaded} loaded, {Failed} failed.",
            result.LoadedPlugins.Count, result.Failures.Count);
    }

    private IDisposable? AddStaticAssets(NuGetPlugin loadedPlugin, out string? message)
    {
        try
        {
            message = null;
            return _staticAssets.Add(loadedPlugin);
        }
        catch (InvalidOperationException exception)
        {
            // Another plugin, for example of another provider, already serves the files of a package of this name.
            _logger.LogWarning("Static files of plugin '{Plugin}' are not served: {Reason}", loadedPlugin.PackageName, exception.Message);
            message = exception.Message;
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(exception, "Static files of plugin '{Plugin}' are not served because their folder cannot be read.", loadedPlugin.PackageName);
            message = $"Static files are not served because their folder cannot be read: {exception.Message}";
            return null;
        }
    }

    // Never falls back to a public feed: whoever published the name of an internal package there would run code in the host.
    private static void ThrowIfFeedsAreUnusable(IReadOnlyList<NuGetFeed> feeds)
    {
        if (feeds.Count == 0)
        {
            throw new InvalidOperationException(
                "No feed is configured, or the value of 'feeds' cannot be read. Add at least one to 'feeds' of the provider, " +
                "such as { \"name\": \"nuget.org\", \"url\": \"https://api.nuget.org/v3/index.json\" }.");
        }

        if (feeds.FirstOrDefault(feed => feed.Url.Length == 0) is { } feedWithoutUrl)
        {
            var name = feedWithoutUrl.Name.Length > 0 ? $"feed '{feedWithoutUrl.Name}'" : $"feed at position {feeds.TakeWhile(feed => feed.Url.Length > 0).Count() + 1}";
            throw new InvalidOperationException(
                $"The {name} has no URL. Add 'url' to its entry in 'feeds' of the provider; in the json block of a page, the key is 'Url'.");
        }
    }

    private static void ThrowIfCacheIsFeedFolder(NuGetPluginLoaderOptions options) =>
        PluginCacheMarker.ThrowIfFeedFolder(options.CacheDirectory!, NuGetPluginPaths.GetLocalFeedDirectories(options.Feeds.Select(feed => feed.Url)));

    private Plugin RegisterTypes(NuGetPlugin loadedPlugin)
    {
        var plugin = Plugin.CreateLoaded(this, loadedPlugin);
        IReadOnlyList<Type> skippedTypes;
        try
        {
            // TypesChanged handlers run here under _loadLock, so they must not call back into this provider's reconcile.
            skippedTypes = _typeProvider.AddAssemblies(loadedPlugin.Assemblies);
        }
        catch (AggregateException exception)
        {
            // Only TypesChanged handlers failed; the types themselves are registered.
            _logger.LogWarning(exception, "Types of plugin '{Plugin}' were added, but a type change handler failed.", loadedPlugin.PackageName);
            plugin.StatusMessage = exception.Message;
            return plugin;
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Types of plugin '{Plugin}' could not be added.", loadedPlugin.PackageName);
            plugin.Status = ServiceStatus.Error;
            plugin.StatusMessage = exception.Message;
            return plugin;
        }

        if (skippedTypes.Count > 0)
        {
            foreach (var skippedType in skippedTypes)
            {
                var registeredAssembly = skippedType.FullName is not null
                    && _typeProvider.TryGetType(skippedType.FullName, out var registeredType)
                        ? registeredType.Assembly.GetName().Name
                        : null;
                _logger.LogWarning(
                    "Type {Type} from {Assembly} was skipped because {RegisteredAssembly} already provides a type with that name.",
                    skippedType.FullName, skippedType.Assembly.GetName().Name, registeredAssembly);
            }

            // A few names only: every private dependency that another plugin bundles too adds all its types.
            var shownTypes = string.Join(", ", skippedTypes.Take(MaximumShownSkippedTypes).Select(type => type.FullName));
            plugin.StatusMessage = skippedTypes.Count > MaximumShownSkippedTypes
                ? $"Skipped {skippedTypes.Count} types already provided by other assemblies, such as {shownTypes} and {skippedTypes.Count - MaximumShownSkippedTypes} more."
                : $"Skipped {skippedTypes.Count} types already provided by other assemblies: {shownTypes}.";
        }

        return plugin;
    }

    private async Task ReconcileAndLogAsync(CancellationToken cancellationToken)
    {
        try
        {
            await ReconcileAsync(cancellationToken);
        }
        catch (Exception exception)
        {
            // Nobody observes this task, so errors are logged here; once stopping they are expected and dropped.
            if (!cancellationToken.IsCancellationRequested)
            {
                _logger.LogError(exception, "Plugin loading failed.");
            }
        }
    }

    private async Task SaveConfigurationAsync(CancellationToken cancellationToken)
    {
        var configurationWriter = this.TryGetFirstParent<IConfigurationWriter>();
        if (configurationWriter is null ||
            !await configurationWriter.WriteConfigurationAsync(this, cancellationToken))
        {
            _logger.LogWarning("The changed plugins were not saved, so the change is lost on restart.");
        }
    }

    private void SetFailedPlugin(Dictionary<string, Plugin> plugins, PluginEntry entry, string reason)
    {
        plugins[entry.PackageName] = Plugin.CreateFailed(this, entry, reason);
        _restartTracker.RecordFailed(entry.PackageName);
    }

    private static bool IsPackage(PluginEntry? entry, string packageName)
    {
        return string.Equals(entry?.PackageName, packageName, StringComparison.OrdinalIgnoreCase);
    }
}
