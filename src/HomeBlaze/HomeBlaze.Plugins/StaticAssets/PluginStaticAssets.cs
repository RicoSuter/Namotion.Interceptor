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
    /// Registers the package of a plugin and its shared packages (the host dependencies with a package directory), each
    /// on its own. Static files of its isolated dependencies are not served.
    /// </summary>
    /// <param name="plugin">The plugin.</param>
    /// <param name="message">Why the files of some of the packages are not served, or null when all are.</param>
    /// <returns>A handle that removes the registrations when disposed.</returns>
    internal IDisposable Add(NuGetPlugin plugin, out string? message)
    {
        foreach (var dependency in plugin.Dependencies)
        {
            if (dependency.Classification == NuGetDependencyClassification.Isolated &&
                dependency.PackageDirectory is { } dependencyDirectory &&
                Directory.Exists(Path.Combine(dependencyDirectory, StaticWebAssetsFolder)))
            {
                logger.LogWarning(
                    "Static files of '{Dependency}' in plugin '{Plugin}' are not served; only those of the plugin package and its shared packages are.",
                    dependency.PackageName, plugin.PackageName);
            }
        }

        var packages = plugin.Dependencies
            .Where(dependency => dependency.Classification == NuGetDependencyClassification.Host)
            .Select(dependency => (dependency.PackageName, dependency.Version, dependency.PackageDirectory))
            .Prepend((plugin.PackageName, plugin.PackageVersion, plugin.PackageDirectory))
            .Where(package => package.PackageDirectory is not null);

        var handles = new List<IDisposable>();
        List<string>? problems = null;
        try
        {
            foreach (var (packageName, version, packageDirectory) in packages)
            {
                try
                {
                    handles.Add(Add(packageName, version, packageDirectory!));
                }
                catch (Exception exception) when (exception is InvalidOperationException or IOException or UnauthorizedAccessException)
                {
                    var problem = exception is InvalidOperationException
                        ? exception.Message
                        : $"Static files of package '{packageName}' are not served because their folder cannot be read: {exception.Message}";
                    logger.LogWarning(exception, "Static files of plugin '{Plugin}' are not all served: {Reason}", plugin.PackageName, problem);
                    (problems ??= []).Add(problem);
                }
            }
        }
        catch
        {
            handles.ForEach(handle => handle.Dispose());
            throw;
        }

        message = problems is null ? null : string.Join(" ", problems);
        return new Registrations(handles);
    }

    /// <summary>
    /// Registers a package. A package of the same name and version is registered once, also from another directory, and
    /// stays until the handle of its last registration is disposed.
    /// </summary>
    /// <exception cref="InvalidOperationException">Another version of a package of the same name is registered.</exception>
    internal IDisposable Add(string packageName, string version, string packageDirectory)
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
            if (state.Packages.TryGetValue(packageName, out var package))
            {
                if (!string.Equals(package.Version, version, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException(
                        $"Static files of package '{packageName}' are served in version {package.Version}, not in version {version}, " +
                        "until a restart.");
                }

                _state = state with { Packages = state.Packages.SetItem(packageName, package with { Directories = package.Directories.Add(directory) }) };
                return new Registration(this, packageName, directory);
            }

            _state = new State(
                state.Packages.Add(packageName, new Package(version, [directory], styleSheets)),
                state.StyleSheets.AddRange(styleSheets));
        }

        RaiseChanged();
        return new Registration(this, packageName, directory);
    }

    /// <summary>
    /// Gets the full path of the static web assets folder of a registered package, ending in a directory separator.
    /// </summary>
    internal bool TryGetDirectory(string packageName, [NotNullWhen(true)] out string? staticWebAssetsDirectory)
    {
        staticWebAssetsDirectory = _state.Packages.GetValueOrDefault(packageName)?.Directories[0];
        return staticWebAssetsDirectory is not null;
    }

    private void Remove(string packageName, string directory)
    {
        lock (_writeLock)
        {
            var state = _state;
            var package = state.Packages[packageName];
            var directories = package.Directories.Remove(directory);
            if (directories.Count > 0)
            {
                // The files of another registration are the same package version, so they are served instead.
                _state = state with { Packages = state.Packages.SetItem(packageName, package with { Directories = directories }) };
                return;
            }

            _state = new State(
                state.Packages.Remove(packageName),
                state.StyleSheets.RemoveAll(package.StyleSheets.Contains));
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

    private sealed record State(ImmutableDictionary<string, Package> Packages, ImmutableArray<string> StyleSheets)
    {
        public static readonly State Empty = new(ImmutableDictionary.Create<string, Package>(StringComparer.OrdinalIgnoreCase), []);
    }

    // Directories holds the folder of each live registration in registration order; the first is served.
    private sealed record Package(string Version, ImmutableList<string> Directories, ImmutableArray<string> StyleSheets);

    private sealed class Registration(PluginStaticAssets owner, string packageName, string directory) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                owner.Remove(packageName, directory);
            }
        }
    }

    private sealed class Registrations(List<IDisposable> handles) : IDisposable
    {
        public void Dispose() => handles.ForEach(handle => handle.Dispose());
    }

    private sealed class NoopHandle : IDisposable
    {
        public static readonly NoopHandle Instance = new();

        public void Dispose()
        {
        }
    }
}
