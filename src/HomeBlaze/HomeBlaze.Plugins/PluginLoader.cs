using HomeBlaze.Plugins.StaticAssets;
using Microsoft.Extensions.Logging;
using Namotion.NuGet.Plugins;
using Namotion.NuGet.Plugins.Configuration;
using Namotion.NuGet.Plugins.Loading;

namespace HomeBlaze.Plugins;

/// <summary>
/// Core bootstrap service that loads NuGet plugins before the subject system starts.
/// </summary>
public class PluginLoader : IDisposable
{
    private NuGetPluginLoader? _loader;
    private readonly PluginConfiguration? _config;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger<PluginLoader> _logger;
    private readonly PluginStaticAssets _staticAssets;
    private readonly List<IDisposable> _staticAssetHandles = [];
    private int _disposed;

    public PluginLoader(
        PluginConfiguration? config,
        ILoggerFactory loggerFactory,
        PluginStaticAssets staticAssets)
    {
        _config = config;
        _loggerFactory = loggerFactory;
        _logger = loggerFactory.CreateLogger<PluginLoader>();
        _staticAssets = staticAssets;
    }

    public string? CacheDirectory => _config?.CacheDirectory;

    public NuGetPluginLoader? Loader => _loader;

    public NuGetPluginLoadResult? LoadResult { get; private set; }

    public async Task<NuGetPluginLoadResult?> LoadPluginsAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed != 0, this);

        if (_config == null)
        {
            _logger.LogInformation("No plugin configuration found. Skipping plugin loading.");
            return null;
        }

        if (_config.CacheDirectory != null)
        {
            var localFeedDirectories = _config.Feeds
                .Select(feed => feed.Url)
                .Where(url => Path.IsPathRooted(url) && !Uri.IsWellFormedUriString(url, UriKind.Absolute));
            PluginCacheMarker.ThrowIfFeedFolder(_config.CacheDirectory, localFeedDirectories);

            if (PluginCacheMarker.ClearIfRequested(_config.CacheDirectory))
            {
                _logger.LogInformation("Cleared the plugin cache as requested.");
            }
            else if (File.Exists(Path.Combine(_config.CacheDirectory, PluginCacheMarker.FileName)))
            {
                _logger.LogWarning("The plugin cache could not be cleared. It is tried again at the next start.");
            }
        }

        var options = _config.ToLoaderOptions(HostDependencyResolver.FromDepsJson());
        _loader = new NuGetPluginLoader(options, _loggerFactory.CreateLogger<NuGetPluginLoader>());

        _logger.LogInformation("Loading {Count} plugins...", _config.PluginReferences.Count);
        var result = await _loader.LoadPluginsAsync(_config.PluginReferences, cancellationToken);
        LoadResult = result;

        if (result.Failures.Count > 0)
        {
            foreach (var failure in result.Failures)
            {
                _logger.LogError("Plugin '{Plugin}' failed to load: {Reason}",
                    failure.PackageName, failure.Reason);
            }
        }

        foreach (var plugin in result.LoadedPlugins)
        {
            try
            {
                _staticAssetHandles.Add(_staticAssets.Add(plugin));
            }
            catch (InvalidOperationException exception)
            {
                _logger.LogError(exception, "Static files of plugin '{Plugin}' are not served.", plugin.PackageName);
            }
        }

        _logger.LogInformation("Plugin loading complete: {Loaded} loaded, {Failed} failed.",
            result.LoadedPlugins.Count, result.Failures.Count);

        return result;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            // Before the loader: with no cache directory it deletes its temporary cache, which holds the files.
            foreach (var handle in _staticAssetHandles)
            {
                handle.Dispose();
            }

            _staticAssetHandles.Clear();
            _loader?.Dispose();
            _loader = null;
        }
    }
}
