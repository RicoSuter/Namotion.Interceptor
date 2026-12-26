using Namotion.NuGet.Plugins.Loading;
using NuGet.Versioning;
using Xunit;

namespace Namotion.NuGet.Plugins.Tests.Loading;

public class SharedHostAssemblyRegistryTests
{
    [Fact]
    public void WhenAnotherRegistryRegisteredADifferentVersion_ThenAddPackageReturnsTheRegisteredVersion()
    {
        // Arrange
        const string packageName = "RegistryTestsDifferentVersion";
        using var firstRegistry = new SharedHostAssemblyRegistry();
        using var secondRegistry = new SharedHostAssemblyRegistry();
        firstRegistry.AddPackage(packageName, new NuGetVersion(1, 6, 0), []);

        // Act
        var registeredVersion = secondRegistry.AddPackage(packageName, new NuGetVersion(2, 1, 0), []);

        // Assert
        Assert.Equal(new NuGetVersion(1, 6, 0), registeredVersion);
        Assert.Equal(new NuGetVersion(1, 6, 0), secondRegistry.GetVersion(packageName));
    }

    [Fact]
    public void WhenOneOfTwoOwnersIsDisposed_ThenTheVersionStaysRegistered()
    {
        // Arrange
        const string packageName = "RegistryTestsTwoOwners";
        using var firstRegistry = new SharedHostAssemblyRegistry();
        var secondRegistry = new SharedHostAssemblyRegistry();
        firstRegistry.AddPackage(packageName, new NuGetVersion(1, 6, 0), []);
        secondRegistry.AddPackage(packageName, new NuGetVersion(1, 6, 0), []);

        // Act
        secondRegistry.Dispose();

        // Assert
        Assert.Equal(new NuGetVersion(1, 6, 0), firstRegistry.GetVersion(packageName));
    }

    [Fact]
    public void WhenTheLastOwnerIsDisposedBeforeAnAssemblyLoads_ThenTheVersionIsForgotten()
    {
        // Arrange
        const string packageName = "RegistryTestsLastOwner";
        using var otherRegistry = new SharedHostAssemblyRegistry();
        var registry = new SharedHostAssemblyRegistry();
        registry.AddPackage(packageName, new NuGetVersion(1, 6, 0), []);

        // Act
        registry.Dispose();

        // Assert
        Assert.Null(otherRegistry.GetVersion(packageName));
    }
}
