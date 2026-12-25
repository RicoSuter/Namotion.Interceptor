using System.Diagnostics.CodeAnalysis;
using System.Reflection;

namespace Namotion.NuGet.Plugins.Resolution;

/// <summary>
/// The assemblies of the runtime's trusted platform assembly list, which the default load context resolves:
/// those of the running shared frameworks and of the host application. A package whose id equals one of
/// their names is provided by the host.
/// </summary>
internal sealed class TrustedPlatformAssemblies
{
    private readonly IReadOnlyDictionary<string, string> _pathsByName;

    /// <param name="pathsByName">The assembly file paths by assembly name, compared case-insensitively.</param>
    internal TrustedPlatformAssemblies(IReadOnlyDictionary<string, string> pathsByName)
    {
        _pathsByName = pathsByName;
    }

    /// <summary>
    /// Gets the list of the running process, which is empty where the runtime does not provide one,
    /// as in single file and native AOT applications.
    /// </summary>
    public static TrustedPlatformAssemblies Current { get; } = new(ReadCurrentPaths());

    public bool Contains(string assemblyName) => _pathsByName.ContainsKey(assemblyName);

    /// <summary>
    /// Reads the assembly version from the assembly file, without loading the assembly.
    /// </summary>
    public bool TryGetVersion(string assemblyName, [NotNullWhen(true)] out Version? version)
    {
        version = _pathsByName.TryGetValue(assemblyName, out var path)
            ? AssemblyName.GetAssemblyName(path).Version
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
