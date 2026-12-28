using NuGet.Versioning;

namespace Namotion.NuGet.Plugins.Resolution;

/// <summary>
/// A package of a resolved dependency graph.
/// </summary>
/// <param name="PackageName">The NuGet package identifier.</param>
/// <param name="Version">The resolved version.</param>
/// <param name="Requirements">The dependencies this version declares with their version ranges, including those of the packages the host provides.</param>
internal sealed record DependencyNode(string PackageName, NuGetVersion Version, IReadOnlyList<(string PackageId, VersionRange VersionRange)> Requirements);
