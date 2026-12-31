namespace Namotion.NuGet.Plugins;

/// <summary>
/// Describes a dependency of a loaded plugin and how it was classified.
/// </summary>
public record NuGetPluginDependency
{
    /// <summary>
    /// Gets the NuGet package name.
    /// </summary>
    public required string PackageName { get; init; }

    /// <summary>
    /// Gets the resolved version string.
    /// </summary>
    public required string Version { get; init; }

    /// <summary>
    /// Gets how this dependency was classified (Host, Entry, or Isolated).
    /// </summary>
    public required NuGetDependencyClassification Classification { get; init; }

    /// <summary>
    /// Gets the folder the dependency package was unpacked to, or null for a package the host or the shared framework provides.
    /// </summary>
    public string? PackageDirectory { get; init; }
}
