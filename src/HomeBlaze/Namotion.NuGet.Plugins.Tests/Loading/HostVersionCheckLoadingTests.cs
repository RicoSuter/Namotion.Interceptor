using Namotion.NuGet.Plugins.Configuration;
using Namotion.NuGet.Plugins.Loading;
using Xunit;

namespace Namotion.NuGet.Plugins.Tests.Loading;

public sealed class HostVersionCheckLoadingTests : IDisposable
{
    private const string PluginName = "VersionCheckPlugin";

    private const string LibraryName = "VersionCheckLibrary";

    private const string HostPackageName = "VersionCheckHostLibrary";

    private readonly string _feedDirectory = CreateDirectory();
    private readonly string _cacheDirectory = CreateDirectory();

    [Theory]
    [InlineData("9.2.0")]
    [InlineData("10.0.0")]
    public async Task WhenAPluginRequiresANewerMajorOrMinorVersionOfAHostPackage_ThenItFailsWithTheConflict(string requiredVersion)
    {
        // Arrange
        TestPackageWriter.Write(_feedDirectory, PluginName, "1.0.0", null, (HostPackageName, requiredVersion));
        using var loader = new NuGetPluginLoader(CreateOptions(HostPackageName, new Version(9, 1, 0)));

        // Act
        var result = await loader.LoadPluginsAsync(
            [new NuGetPluginReference(PluginName, "1.0.0")],
            CancellationToken.None);

        // Assert
        Assert.Empty(result.LoadedPlugins);
        var failure = Assert.Single(result.Failures);
        Assert.Equal(PluginName, failure.PackageName);
        Assert.Equal($"Host version conflicts: {HostPackageName} requires {requiredVersion} but host has 9.1.0", failure.Reason);
        var conflict = Assert.IsType<NuGetPluginHostConflict>(Assert.Single(failure.Conflicts!));
        Assert.Equal(new NuGetPluginHostConflict(HostPackageName, requiredVersion, "9.1.0", PluginName), conflict);
    }

    [Theory]
    [InlineData("9.1.0")]
    [InlineData("9.1.5")]
    [InlineData("9.0.0")]
    [InlineData("8.5.0")]
    [InlineData("(, 10.0.0]")]
    public async Task WhenAPluginRequiresAVersionTheHostPackageCovers_ThenItLoads(string requiredVersion)
    {
        // Arrange
        TestPackageWriter.Write(_feedDirectory, PluginName, "1.0.0", null, (HostPackageName, requiredVersion));
        using var loader = new NuGetPluginLoader(CreateOptions(HostPackageName, new Version(9, 1, 0)));

        // Act
        var result = await loader.LoadPluginsAsync(
            [new NuGetPluginReference(PluginName, "1.0.0")],
            CancellationToken.None);

        // Assert
        Assert.True(result.Success, string.Join(", ", result.Failures.Select(failure => failure.Reason)));
        Assert.Equal(PluginName, Assert.Single(result.LoadedPlugins).PackageName);
    }

    [Fact]
    public async Task WhenATransitiveDependencyRequiresAnOlderMajorVersionOfAHostPackage_ThenThePluginLoads()
    {
        // Arrange
        TestPackageWriter.Write(_feedDirectory, PluginName, "1.0.0", null, (LibraryName, "1.0.0"));
        TestPackageWriter.Write(_feedDirectory, LibraryName, "1.0.0", null, ("Newtonsoft.Json", "12.0.3"));
        using var loader = new NuGetPluginLoader(CreateOptions("Newtonsoft.Json", new Version(13, 0, 4)));

        // Act
        var result = await loader.LoadPluginsAsync(
            [new NuGetPluginReference(PluginName, "1.0.0")],
            CancellationToken.None);

        // Assert
        Assert.True(result.Success, string.Join(", ", result.Failures.Select(failure => failure.Reason)));
        Assert.Single(result.LoadedPlugins);
    }

    [Fact]
    public async Task WhenSeveralPackagesRequireAHostPackage_ThenTheHighestMinimumVersionIsChecked()
    {
        // Arrange -- the plugin, visited first, requires the higher version
        TestPackageWriter.Write(_feedDirectory, PluginName, "1.0.0", null, (HostPackageName, "9.2.0"), (LibraryName, "1.0.0"));
        TestPackageWriter.Write(_feedDirectory, LibraryName, "1.0.0", null, (HostPackageName, "9.0.0"));
        using var loader = new NuGetPluginLoader(CreateOptions(HostPackageName, new Version(9, 1, 0)));

        // Act
        var result = await loader.LoadPluginsAsync(
            [new NuGetPluginReference(PluginName, "1.0.0")],
            CancellationToken.None);

        // Assert
        var failure = Assert.Single(result.Failures);
        Assert.Equal($"Host version conflicts: {HostPackageName} requires 9.2.0 but host has 9.1.0", failure.Reason);
    }

    [Fact]
    public async Task WhenACousinRequiresAHigherVersion_ThenTheDependenciesOnlyTheLowerVersionNeededAreNotLoadedOrChecked()
    {
        // Arrange -- the first cousin requires A 1.0, which needs the old library; the second requires A 2.0, which does not
        const string upgradedName = "VersionCheckUpgraded";
        const string firstCousinName = "VersionCheckFirstCousin";
        const string secondCousinName = "VersionCheckSecondCousin";
        TestPackageWriter.Write(_feedDirectory, PluginName, "1.0.0", null, (firstCousinName, "1.0.0"), (secondCousinName, "1.0.0"));
        TestPackageWriter.Write(_feedDirectory, upgradedName, "1.0.0", null, (LibraryName, "1.0.0"));
        TestPackageWriter.Write(_feedDirectory, upgradedName, "2.0.0", null);
        TestPackageWriter.Write(_feedDirectory, firstCousinName, "1.0.0", null, (upgradedName, "1.0.0"));
        TestPackageWriter.Write(_feedDirectory, secondCousinName, "1.0.0", null, (upgradedName, "2.0.0"));
        TestPackageWriter.Write(_feedDirectory, LibraryName, "1.0.0", null, (HostPackageName, "9.2.0"));
        using var loader = new NuGetPluginLoader(CreateOptions(HostPackageName, new Version(9, 1, 0)));

        // Act
        var result = await loader.LoadPluginsAsync(
            [new NuGetPluginReference(PluginName, "1.0.0")],
            CancellationToken.None);

        // Assert
        Assert.True(result.Success, string.Join(", ", result.Failures.Select(failure => failure.Reason)));
        var plugin = Assert.Single(result.LoadedPlugins);
        Assert.DoesNotContain(plugin.Dependencies, dependency => dependency.PackageName == LibraryName);
        Assert.Equal("2.0.0", Assert.Single(plugin.Dependencies, dependency => dependency.PackageName == upgradedName).Version);
    }

    public void Dispose()
    {
        Directory.Delete(_feedDirectory, recursive: true);
        Directory.Delete(_cacheDirectory, recursive: true);
    }

    private NuGetPluginLoaderOptions CreateOptions(string hostPackageName, Version hostVersion)
    {
        return new NuGetPluginLoaderOptions
        {
            Feeds = [new NuGetFeed("local", _feedDirectory)],
            CacheDirectory = _cacheDirectory,
            HostDependencies = HostDependencyResolver.FromAssemblies((hostPackageName, hostVersion)),
        };
    }

    private static string CreateDirectory()
    {
        return Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "HostVersionCheck_" + Guid.NewGuid().ToString("N"))).FullName;
    }
}
