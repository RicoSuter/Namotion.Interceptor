using Namotion.NuGet.Plugins.Configuration;
using Namotion.NuGet.Plugins.Loading;
using Xunit;

namespace Namotion.NuGet.Plugins.Tests.Loading;

/// <summary>
/// Loads plugins by a package name in another casing than the id in their nuspec.
/// </summary>
public class PackageNameCasingLoadingTests : IClassFixture<ReferenceVerificationFixture>
{
    private const string PluginName = "CasingPlugin";

    private const string RequestedPluginName = "casingplugin";

    // Without an assembly, so no test loads it into the default context.
    private const string ContractsName = "CasingContracts";

    private readonly string _feedDirectory;
    private readonly string _cacheDirectory;

    public PackageNameCasingLoadingTests(ReferenceVerificationFixture fixture)
    {
        _feedDirectory = fixture.CreateDirectory();
        _cacheDirectory = fixture.CreateDirectory();
        TestPackageWriter.Write(_feedDirectory, ContractsName, "1.0.0", null);
        TestPackageWriter.Write(_feedDirectory, PluginName, "1.0.0", null, (ContractsName, "1.0.0"));
        TestPackageWriter.AddFile(_feedDirectory, PluginName, "1.0.0", "plugin.json", $$"""{ "hostDependencies": ["{{ContractsName}}"] }""");
    }

    [Fact]
    public async Task WhenAPluginIsRequestedInAnotherCasing_ThenItKeepsItsManifestMetadataAndPackageDirectory()
    {
        // Arrange
        using var loader = new NuGetPluginLoader(CreateOptions());

        // Act
        var result = await loader.LoadAsync(RequestedPluginName);

        // Assert
        result.AssertSuccess();
        var plugin = Assert.Single(result.LoadedPlugins);
        Assert.Equal("Test package.", plugin.Metadata.Description);
        Assert.NotNull(plugin.Nuspec);
        Assert.NotNull(plugin.PluginManifest);
        Assert.NotNull(plugin.PackageDirectory);
        Assert.True(File.Exists(Path.Combine(plugin.PackageDirectory, "plugin.json")));
    }

    [Fact]
    public async Task WhenAPluginIsRequestedInAnotherCasing_ThenItsManifestHostDependenciesApply()
    {
        // Arrange
        using var loader = new NuGetPluginLoader(CreateOptions());

        // Act
        var result = await loader.LoadAsync(RequestedPluginName);

        // Assert
        result.AssertSuccess();
        var dependency = Assert.Single(
            Assert.Single(result.LoadedPlugins).Dependencies, dependency => dependency.PackageName == ContractsName);
        Assert.Equal(NuGetDependencyClassification.Host, dependency.Classification);
    }

    private NuGetPluginLoaderOptions CreateOptions()
    {
        return new NuGetPluginLoaderOptions
        {
            Feeds = [new NuGetFeed("local", _feedDirectory)],
            CacheDirectory = _cacheDirectory,
        };
    }
}
