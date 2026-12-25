using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;

namespace Namotion.NuGet.Plugins.Resolution;

/// <summary>
/// The assemblies of the runtime's trusted platform assembly list, which the default load context resolves:
/// those of the running shared frameworks and of the host application. A package whose id equals the name
/// of a shared framework assembly is provided by the host.
/// </summary>
internal sealed class TrustedPlatformAssemblies
{
    private readonly IReadOnlyDictionary<string, string> _pathsByName;
    private readonly string _applicationDirectory;
    private readonly ConcurrentDictionary<string, Version?> _frameworkVersions = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="pathsByName">The assembly file paths by assembly name, compared case-insensitively.</param>
    /// <param name="applicationDirectory">The host application's directory; an assembly outside it belongs to a shared framework.</param>
    internal TrustedPlatformAssemblies(IReadOnlyDictionary<string, string> pathsByName, string applicationDirectory)
    {
        _pathsByName = pathsByName;
        _applicationDirectory = applicationDirectory;
    }

    /// <summary>
    /// Gets the list of the running process, which is empty where the runtime does not provide one,
    /// as in single file and native AOT applications.
    /// </summary>
    public static TrustedPlatformAssemblies Current { get; } = new(ReadCurrentPaths(), AppContext.BaseDirectory);

    /// <summary>
    /// Gets whether the default load context resolves the assembly, from a shared framework or the host application.
    /// </summary>
    public bool Contains(string assemblyName) => _pathsByName.ContainsKey(assemblyName);

    /// <summary>
    /// Gets the version of the assembly when a shared framework provides it, read from the assembly file
    /// without loading the assembly. A self-contained application carries no shared framework, so this
    /// returns false for each of its assemblies.
    /// </summary>
    public bool TryGetFrameworkVersion(string assemblyName, [NotNullWhen(true)] out Version? version)
    {
        version = _pathsByName.TryGetValue(assemblyName, out var path) &&
            !path.StartsWith(_applicationDirectory, StringComparison.Ordinal)
                ? _frameworkVersions.GetOrAdd(assemblyName, static (_, assemblyPath) => AssemblyName.GetAssemblyName(assemblyPath).Version, path)
                : null;
        return version != null;
    }

    private static Dictionary<string, string> ReadCurrentPaths()
    {
        var pathsByName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is string list)
        {
            foreach (var path in list.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                pathsByName.TryAdd(Path.GetFileNameWithoutExtension(path), path);
            }
        }

        return pathsByName;
    }
}
