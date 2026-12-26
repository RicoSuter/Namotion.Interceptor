using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.Loader;
using NuGet.Versioning;

namespace Namotion.NuGet.Plugins.Loading;

/// <summary>
/// Manages the external host packages shared in the default context across all NuGetPluginLoader instances,
/// one version per package. Each instance tracks the assembly paths it registered. On disposal, only those
/// paths are removed. The Resolving handler tries all registered paths for a given assembly name until one succeeds.
/// A package's version stays registered while an instance that registered it is alive, and afterwards for
/// the rest of the process once an assembly of the package is loaded, because the default context cannot unload it.
/// When using multiple loader instances, sharing a single CacheDirectory is
/// recommended to avoid redundant downloads.
/// </summary>
internal class SharedHostAssemblyRegistry : IDisposable
{
    private static readonly Lock StaticLock = new();
    private static readonly ConcurrentDictionary<string, HashSet<string>> SharedAssemblyPaths
        = new(StringComparer.OrdinalIgnoreCase);

    // Guarded by StaticLock.
    private static readonly Dictionary<string, SharedPackage> SharedPackages = new(StringComparer.OrdinalIgnoreCase);

    private static int _instanceCount;

    private readonly HashSet<string> _ownedPaths = new(StringComparer.OrdinalIgnoreCase);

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
    /// Registers a package version and its assembly paths, unless another version of the package is registered.
    /// Returns the registered version.
    /// </summary>
    public NuGetVersion AddPackage(string packageName, NuGetVersion version, IReadOnlyList<string> assemblyPaths)
    {
        lock (StaticLock)
        {
            if (!SharedPackages.TryGetValue(packageName, out var package))
            {
                package = new SharedPackage(version);
                SharedPackages[packageName] = package;
            }
            else if (package.Version != version)
            {
                return package.Version;
            }

            package.Owners.Add(this);
            foreach (var path in assemblyPaths)
            {
                var assemblyName = Path.GetFileNameWithoutExtension(path);
                package.AssemblyNames.Add(assemblyName);
                SharedAssemblyPaths
                    .GetOrAdd(assemblyName, _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase))
                    .Add(path);
                _ownedPaths.Add(path);
            }

            return version;
        }
    }

    private static Assembly? OnDefaultContextResolving(AssemblyLoadContext context, AssemblyName assemblyName)
    {
        if (assemblyName.Name != null &&
            SharedAssemblyPaths.TryGetValue(assemblyName.Name, out var paths))
        {
            string[] snapshot;
            lock (StaticLock)
            {
                snapshot = [.. paths];
            }

            foreach (var path in snapshot)
            {
                if (File.Exists(path))
                {
                    return context.LoadFromAssemblyPath(path);
                }
            }
        }

        return null;
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;

            lock (StaticLock)
            {
                foreach (var (assemblyName, paths) in SharedAssemblyPaths)
                {
                    paths.ExceptWith(_ownedPaths);
                    if (paths.Count == 0)
                    {
                        SharedAssemblyPaths.TryRemove(assemblyName, out _);
                    }
                }

                _ownedPaths.Clear();

                foreach (var (packageName, package) in SharedPackages)
                {
                    if (package.Owners.Remove(this) && package.Owners.Count == 0 && !IsLoaded(package))
                    {
                        SharedPackages.Remove(packageName);
                    }
                }

                if (--_instanceCount == 0)
                {
                    AssemblyLoadContext.Default.Resolving -= OnDefaultContextResolving;
                }
            }
        }
    }

    private static bool IsLoaded(SharedPackage package)
    {
        return AssemblyLoadContext.Default.Assemblies.Any(assembly =>
            assembly.GetName().Name is { } name && package.AssemblyNames.Contains(name));
    }

    private sealed class SharedPackage(NuGetVersion version)
    {
        public NuGetVersion Version { get; } = version;

        public HashSet<string> AssemblyNames { get; } = new(StringComparer.OrdinalIgnoreCase);

        public HashSet<SharedHostAssemblyRegistry> Owners { get; } = [];
    }
}
