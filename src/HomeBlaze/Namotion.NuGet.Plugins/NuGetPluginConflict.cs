namespace Namotion.NuGet.Plugins;

/// <summary>
/// Base type for plugin version conflicts.
/// </summary>
public abstract record NuGetPluginConflict(string PackageName);

/// <summary>
/// A conflict between a plugin's dependency version and the host's loaded version. <see cref="RequiredVersion"/> is the
/// minimum version for a package in the host's dependency map, and the version range for an external host package
/// whose version an earlier load call loaded.
/// </summary>
public record NuGetPluginHostConflict(
    string PackageName,
    string RequiredVersion,
    string HostVersion,
    string PluginName) : NuGetPluginConflict(PackageName);

/// <summary>
/// A conflict where multiple plugins require incompatible version ranges for a shared package.
/// </summary>
public record NuGetPluginRangeConflict(
    string PackageName,
    IReadOnlyList<(string PluginName, string VersionRange)> PluginRanges) : NuGetPluginConflict(PackageName);
