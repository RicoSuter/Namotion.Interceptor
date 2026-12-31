using Namotion.NuGet.Plugins.Loading;
using Namotion.NuGet.Plugins.Resolution;
using NuGet.Versioning;
using Xunit;

namespace Namotion.NuGet.Plugins.Tests.Loading;

public class SharedHostAssemblyRegistryTests
{
    [Fact]
    public void WhenAnotherRegistryRegisteredADifferentVersion_ThenAddPackageThrows()
    {
        // Arrange
        const string packageName = "RegistryTestsDifferentVersion";
        using var firstRegistry = new SharedHostAssemblyRegistry();
        using var secondRegistry = new SharedHostAssemblyRegistry();
        firstRegistry.AddPackage(new DependencyNode(packageName, new NuGetVersion(1, 6, 0), []), []);

        // Act & Assert
        Assert.Throws<InvalidOperationException>(() => secondRegistry.AddPackage(new DependencyNode(packageName, new NuGetVersion(2, 1, 0), []), []));
        Assert.Equal(new NuGetVersion(1, 6, 0), secondRegistry.GetPackage(packageName)?.Version);
    }

    [Fact]
    public void WhenTheRegistryIsDisposed_ThenAddPackageThrowsAndRegistersNothing()
    {
        // Arrange
        const string packageName = "RegistryTestsDisposed";
        using var otherRegistry = new SharedHostAssemblyRegistry();
        var registry = new SharedHostAssemblyRegistry();
        registry.Dispose();

        // Act & Assert
        Assert.Throws<ObjectDisposedException>(() => registry.AddPackage(new DependencyNode(packageName, new NuGetVersion(1, 6, 0), []), []));
        Assert.Null(otherRegistry.GetPackage(packageName)?.Version);
    }

    [Fact]
    public void WhenOneOfTwoOwnersIsDisposed_ThenTheVersionStaysRegistered()
    {
        // Arrange
        const string packageName = "RegistryTestsTwoOwners";
        using var firstRegistry = new SharedHostAssemblyRegistry();
        var secondRegistry = new SharedHostAssemblyRegistry();
        firstRegistry.AddPackage(new DependencyNode(packageName, new NuGetVersion(1, 6, 0), []), []);
        secondRegistry.AddPackage(new DependencyNode(packageName, new NuGetVersion(1, 6, 0), []), []);

        // Act
        secondRegistry.Dispose();

        // Assert
        Assert.Equal(new NuGetVersion(1, 6, 0), firstRegistry.GetPackage(packageName)?.Version);
    }

    [Fact]
    public void WhenTheLastOwnerIsDisposedBeforeAnAssemblyLoads_ThenTheVersionIsForgotten()
    {
        // Arrange
        const string packageName = "RegistryTestsLastOwner";
        using var otherRegistry = new SharedHostAssemblyRegistry();
        var registry = new SharedHostAssemblyRegistry();
        registry.AddPackage(new DependencyNode(packageName, new NuGetVersion(1, 6, 0), []), []);

        // Act
        registry.Dispose();

        // Assert
        Assert.Null(otherRegistry.GetPackage(packageName)?.Version);
    }

    [Fact]
    public void WhenUnusedPackagesAreReleased_ThenOnlyTheUsedPackageStaysRegistered()
    {
        // Arrange
        const string usedPackageName = "RegistryTestsUsed";
        const string unusedPackageName = "RegistryTestsUnused";
        using var registry = new SharedHostAssemblyRegistry();
        registry.AddPackage(new DependencyNode(usedPackageName, new NuGetVersion(1, 0, 0), []), []);
        registry.AddPackage(new DependencyNode(unusedPackageName, new NuGetVersion(1, 0, 0), []), []);

        // Act
        registry.ReleaseUnusedPackages(new HashSet<string>([usedPackageName]));

        // Assert
        Assert.Equal(new NuGetVersion(1, 0, 0), registry.GetPackage(usedPackageName)?.Version);
        Assert.Null(registry.GetPackage(unusedPackageName)?.Version);
    }
}
