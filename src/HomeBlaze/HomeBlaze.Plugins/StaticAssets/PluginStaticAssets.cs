using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Logging;
using Namotion.NuGet.Plugins;
using Namotion.NuGet.Plugins.Loading;

namespace HomeBlaze.Plugins.StaticAssets;

/// <summary>
/// Knows the static web assets (the <c>staticwebassets</c> folder) of the loaded plugin packages. Reads take no lock.
/// </summary>
public sealed class PluginStaticAssets(ILogger<PluginStaticAssets> logger)
{
    private const string StaticWebAssetsFolder = "staticwebassets";

    private readonly Lock _writeLock = new();

    // Replaced as a whole under _writeLock, so a reader never sees a directory without its style sheets.
    private volatile State _state = State.Empty;

    /// <summary>
    /// Gets the URLs (<c>_content/{package}/{file}</c>) of the scoped style bundles of the registered packages, in registration order.
    /// </summary>
    public ImmutableArray<string> StyleSheets => _state.StyleSheets;

    /// <summary>
    /// Occurs after a package was registered or removed, on the thread that changed the registration, when the new
    /// <see cref="StyleSheets"/> and directories are already visible. An exception of a handler is logged and not rethrown,
    /// and the handlers after it still run.
    /// </summary>
    public event Action? Changed;

    /// <summary>
    /// Registers the package of a plugin. Static files of its isolated dependencies are not served.
    /// </summary>
    /// <returns>A handle that removes the registration when disposed.</returns>
    /// <exception cref="InvalidOperationException">A package of the same name is registered.</exception>
    public IDisposable Add(NuGetPlugin plugin)
    {
        foreach (var dependency in plugin.Dependencies)
        {
            if (dependency.Classification == NuGetDependencyClassification.Isolated &&
                dependency.PackageDirectory is { } dependencyDirectory &&
                Directory.Exists(Path.Combine(dependencyDirectory, StaticWebAssetsFolder)))
            {
                logger.LogWarning(
                    "Static files of '{Dependency}' in plugin '{Plugin}' are not served; only the plugin package's own files are.",
                    dependency.PackageName, plugin.PackageName);
            }
        }

        return plugin.PackageDirectory is { } packageDirectory
            ? Add(plugin.PackageName, packageDirectory)
            : NoopHandle.Instance;
    }

    internal IDisposable Add(string packageName, string packageDirectory)
    {
        var directory = Path.Combine(Path.GetFullPath(packageDirectory), StaticWebAssetsFolder) + Path.DirectorySeparatorChar;
        if (!Directory.Exists(directory))
        {
            return NoopHandle.Instance;
        }

        // Mirrors what {App}.styles.css imports for project references: the scoped bundle only.
        var styleSheets = Directory
            .EnumerateFiles(directory, "*.bundle.scp.css", SearchOption.TopDirectoryOnly)
            .Select(file => $"_content/{packageName}/{Path.GetFileName(file)}")
            .Order(StringComparer.Ordinal)
            .ToImmutableArray();

        lock (_writeLock)
        {
            var state = _state;
            if (state.Directories.ContainsKey(packageName))
            {
                throw new InvalidOperationException($"Static files of package '{packageName}' are already registered.");
            }

            _state = new State(
                state.Directories.Add(packageName, directory),
                state.StyleSheets.AddRange(styleSheets));
        }

        RaiseChanged();
        return new Registration(this, packageName, styleSheets);
    }

    /// <summary>
    /// Gets the full path of the static web assets folder of a registered package, ending in a directory separator.
    /// </summary>
    internal bool TryGetDirectory(string packageName, [NotNullWhen(true)] out string? staticWebAssetsDirectory)
    {
        return _state.Directories.TryGetValue(packageName, out staticWebAssetsDirectory);
    }

    private void Remove(string packageName, ImmutableArray<string> styleSheets)
    {
        lock (_writeLock)
        {
            var state = _state;
            _state = new State(
                state.Directories.Remove(packageName),
                state.StyleSheets.RemoveAll(styleSheets.Contains));
        }

        RaiseChanged();
    }

    private void RaiseChanged()
    {
        // Each handler on its own, so one that throws does not leave the others, such as other circuits, stale.
        foreach (var handler in Changed?.GetInvocationList() ?? [])
        {
            try
            {
                ((Action)handler)();
            }
            catch (Exception exception)
            {
                // Not rethrown: the registration has changed already, and its caller would lose the handle or skip other removals.
                logger.LogError(exception, "A handler of the plugin static files change failed.");
            }
        }
    }

    private sealed record State(ImmutableDictionary<string, string> Directories, ImmutableArray<string> StyleSheets)
    {
        public static readonly State Empty = new(ImmutableDictionary.Create<string, string>(StringComparer.OrdinalIgnoreCase), []);
    }

    private sealed class Registration(PluginStaticAssets owner, string packageName, ImmutableArray<string> styleSheets) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                owner.Remove(packageName, styleSheets);
            }
        }
    }

    private sealed class NoopHandle : IDisposable
    {
        public static readonly NoopHandle Instance = new();

        public void Dispose()
        {
        }
    }
}
