namespace Namotion.NuGet.Plugins.Configuration;

/// <summary>
/// A reference to a NuGet package to load as a plugin.
/// </summary>
/// <param name="PackageName">The NuGet package identifier.</param>
/// <param name="Version">The package version to load, or null for the latest listed version that supports the target framework.</param>
public record NuGetPluginReference(string PackageName, string? Version = null);
