using Namotion.NuGet.Plugins.Configuration;
using Namotion.NuGet.Plugins.Loading;
using Xunit;

namespace Namotion.NuGet.Plugins.Tests.Loading;

public sealed class HostVersionCheckLoadingTests : IDisposable
{
    private const string PluginName = "VersionCheckPlugin";

    private const string HostPackageName = "VersionCheckHostLibrary";

    private readonly string _feedDirectory = CreateDirectory();
    private readonly string _cacheDirectory = CreateDirectory();

    [Theory]
    [InlineData("9.2.0")]
    [InlineData("8.0.0")]
    [InlineData("10.0.0")]
    public async Task WhenAPluginRequiresAnIncompatibleVersionOfAHostPackage_ThenItFailsWithTheConflict(string requiredVersion)
    {
        // Arrange
        TestPackageWriter.Write(_feedDirectory, PluginName, "1.0.0", null, (HostPackageName, requiredVersion));
        using var loader = new NuGetPluginLoader(CreateOptions());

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
    [InlineData("(, 10.0.0]")]
    public async Task WhenAPluginRequiresACompatibleVersionOfAHostPackage_ThenItLoads(string requiredVersion)
    {
        // Arrange
        TestPackageWriter.Write(_feedDirectory, PluginName, "1.0.0", null, (HostPackageName, requiredVersion));
        using var loader = new NuGetPluginLoader(CreateOptions());

        // Act
        var result = await loader.LoadPluginsAsync(
            [new NuGetPluginReference(PluginName, "1.0.0")],
            CancellationToken.None);

        // Assert
        Assert.True(result.Success, string.Join(", ", result.Failures.Select(failure => failure.Reason)));
        Assert.Equal(PluginName, Assert.Single(result.LoadedPlugins).PackageName);
    }

    public void Dispose()
    {
        Directory.Delete(_feedDirectory, recursive: true);
        Directory.Delete(_cacheDirectory, recursive: true);
    }

    private NuGetPluginLoaderOptions CreateOptions()
    {
        return new NuGetPluginLoaderOptions
        {
            Feeds = [new NuGetFeed("local", _feedDirectory)],
            CacheDirectory = _cacheDirectory,
            HostDependencies = HostDependencyResolver.FromAssemblies((HostPackageName, new Version(9, 1, 0))),
        };
    }

    private static string CreateDirectory()
    {
        return Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "HostVersionCheck_" + Guid.NewGuid().ToString("N"))).FullName;
    }
}
