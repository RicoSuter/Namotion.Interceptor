using NuGet.DependencyResolver;
using NuGet.Frameworks;
using NuGet.LibraryModel;
using NuGet.Versioning;
using Namotion.NuGet.Plugins.Configuration;

namespace Namotion.NuGet.Plugins.Resolution;

/// <summary>
/// Resolves the packages the host provides, those of its dependency map and those named after a shared framework
/// assembly, to leaf nodes of NuGet's dependency walker: the walker neither looks them up, nor walks their
/// dependencies, nor checks the ranges required of them.
/// </summary>
internal sealed class HostPackageProvider : IDependencyProvider
{
    private readonly HostDependencyResolver _hostDependencies;
    private readonly TrustedPlatformAssemblies _trustedPlatformAssemblies;

    public HostPackageProvider(HostDependencyResolver hostDependencies, TrustedPlatformAssemblies trustedPlatformAssemblies)
    {
        _hostDependencies = hostDependencies;
        _trustedPlatformAssemblies = trustedPlatformAssemblies;
    }

    public bool SupportsType(LibraryDependencyTarget libraryTypeFlag)
    {
        return (libraryTypeFlag & LibraryDependencyTarget.ExternalProject) != 0;
    }

    public Library GetLibrary(LibraryRange libraryRange, NuGetFramework targetFramework)
    {
        var version = _hostDependencies.GetVersion(libraryRange.Name) ??
            (_trustedPlatformAssemblies.TryGetFrameworkVersion(libraryRange.Name, out var assemblyVersion)
                ? new NuGetVersion(assemblyVersion.Major, assemblyVersion.Minor, 0)
                : null);

        return version is null ? null! : new Library
        {
            LibraryRange = libraryRange,
            Identity = new LibraryIdentity(libraryRange.Name, version, LibraryType.ExternalProject),
            Dependencies = [],
            Resolved = true,
        };
    }
}
