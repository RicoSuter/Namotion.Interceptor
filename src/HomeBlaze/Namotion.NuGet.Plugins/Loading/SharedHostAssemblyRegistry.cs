using System.Reflection;
using System.Runtime.Loader;
using NuGet.Versioning;

namespace Namotion.NuGet.Plugins.Loading;

/// <summary>
/// Manages the external host packages shared in the default context across all NuGetPluginLoader instances,
/// one version per package. Each instance registers its own assembly paths of a package; the Resolving handler
/// tries the registered paths for a given assembly name until one succeeds. A package's version stays registered
/// while an instance registers it, and for the rest of the process once the handler resolved one of its assemblies,
/// because the default context cannot unload it.
/// When using multiple loader instances, sharing a single CacheDirectory is
/// recommended to avoid redundant downloads.
/// </summary>
internal class SharedHostAssemblyRegistry : IDisposable
{
    // All static state and _disposed are guarded by StaticLock.
    private static readonly Lock StaticLock = new();
    private static readonly Dictionary<string, SharedPackage> SharedPackages = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, SharedPackage> PackagesByAssemblyName = new(StringComparer.OrdinalIgnoreCase);

    private static int _instanceCount;

    private bool _disposed;

    public SharedHostAssemblyRegistry()
    {
        lock (StaticLock)
        {
            if (++_instanceCount == 1)
            {
                AssemblyLoadContext.Default.Resolving += OnDefaultContextResolving;
            }
        }
    }

    /// <summary>
    /// Gets the registered version of a package, or null when none is.
    /// </summary>
    public NuGetVersion? GetVersion(string packageName)
    {
        lock (StaticLock)
        {
            return SharedPackages.TryGetValue(packageName, out var package) ? package.Version : null;
        }
    }

    /// <summary>
    /// Registers a package version with this instance's assembly paths of it.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The instance is disposed.</exception>
    /// <exception cref="InvalidOperationException">Another version of the package is registered.</exception>
    public void AddPackage(string packageName, NuGetVersion version, IReadOnlyList<string> assemblyPaths)
    {
        lock (StaticLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (!SharedPackages.TryGetValue(packageName, out var package))
            {
                package = new SharedPackage(version);
                SharedPackages[packageName] = package;
            }
            else if (package.Version != version)
            {
                throw new InvalidOperationException(
                    $"The host-shared package '{packageName}' is registered in version {package.Version}, not {version}.");
            }

            if (!package.OwnerPaths.TryGetValue(this, out var paths))
            {
                paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                package.OwnerPaths[this] = paths;
            }

            foreach (var path in assemblyPaths)
            {
                paths.Add(path);
                PackagesByAssemblyName.TryAdd(Path.GetFileNameWithoutExtension(path), package);
            }
        }
    }

    /// <summary>
    /// Removes this instance's registration of every package not in <paramref name="usedPackageNames"/>.
    /// </summary>
    public void ReleaseUnusedPackages(IReadOnlySet<string> usedPackageNames)
    {
        lock (StaticLock)
        {
            foreach (var (packageName, package) in SharedPackages)
            {
                if (!usedPackageNames.Contains(packageName))
                {
                    Release(packageName, package);
                }
            }
        }
    }

    /// <summary>
    /// Gets the path the default context loads an assembly of a registered package from when it resolves it now, or
    /// null when none is registered.
    /// </summary>
    public string? GetAssemblyPath(string assemblyName) => FindAssemblyPath(assemblyName, markResolved: false);

    private static Assembly? OnDefaultContextResolving(AssemblyLoadContext context, AssemblyName assemblyName) =>
        assemblyName.Name is { } name && FindAssemblyPath(name, markResolved: true) is { } path ? context.LoadFromAssemblyPath(path) : null;

    private static string? FindAssemblyPath(string assemblyName, bool markResolved)
    {
        string[] paths;
        lock (StaticLock)
        {
            if (!PackagesByAssemblyName.TryGetValue(assemblyName, out var package))
            {
                return null;
            }

            paths = package.OwnerPaths.Values
                .SelectMany(ownerPaths => ownerPaths)
                .Where(path => string.Equals(Path.GetFileNameWithoutExtension(path), assemblyName, StringComparison.OrdinalIgnoreCase))
                .ToArray();

            // Means "may have loaded": set before loading, so a release during the load keeps the version, also
            // when the load then fails.
            package.IsResolved |= markResolved && paths.Length > 0;
        }

        return paths.FirstOrDefault(File.Exists);
    }

    public void Dispose()
    {
        lock (StaticLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            foreach (var (packageName, package) in SharedPackages)
            {
                Release(packageName, package);
            }

            if (--_instanceCount == 0)
            {
                AssemblyLoadContext.Default.Resolving -= OnDefaultContextResolving;
            }
        }
    }

    /// <summary>
    /// Removes this instance's registration of the package; must hold StaticLock.
    /// </summary>
    private void Release(string packageName, SharedPackage package)
    {
        if (package.OwnerPaths.Remove(this) && package.OwnerPaths.Count == 0 && !package.IsResolved)
        {
            SharedPackages.Remove(packageName);
            foreach (var (assemblyName, mappedPackage) in PackagesByAssemblyName)
            {
                if (mappedPackage == package)
                {
                    PackagesByAssemblyName.Remove(assemblyName);
                }
            }
        }
    }

    private sealed class SharedPackage(NuGetVersion version)
    {
        public NuGetVersion Version { get; } = version;

        public Dictionary<SharedHostAssemblyRegistry, HashSet<string>> OwnerPaths { get; } = [];

        public bool IsResolved { get; set; }
    }
}
