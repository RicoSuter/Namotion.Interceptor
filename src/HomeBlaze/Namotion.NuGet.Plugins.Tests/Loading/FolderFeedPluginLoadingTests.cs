using Xunit;

using Namotion.NuGet.Plugins.Configuration;
using Namotion.NuGet.Plugins.Loading;

namespace Namotion.NuGet.Plugins.Tests.Loading;

[Trait("Category", "Integration")]
public class FolderFeedPluginLoadingTests : IDisposable
{
    private readonly string _cacheDir;

    public FolderFeedPluginLoadingTests()
    {
        _cacheDir = Path.Combine(Path.GetTempPath(), "NuGetFolderFeedTest_" + Guid.NewGuid().ToString("N"));
    }

    [Fact]
    public async Task WhenLoadingFromFolderFeed_ThenResolvesTransitiveDependencies()
    {
        // Arrange
        var pluginsFolder = FindPluginsFolder();
        var options = CreateOptions(pluginsFolder);

        using var loader = new NuGetPluginLoader(options);

        // Act
        var result = await loader.LoadPluginsAsync(
            [new NuGetPluginReference("MyCompany.SamplePlugin1.HomeBlaze", "1.0.0")],
            CancellationToken.None);

        // Assert
        Assert.True(result.Success, string.Join(", ", result.Failures.Select(failure => failure.Reason)));
        Assert.Single(result.LoadedPlugins);

        var plugin = result.LoadedPlugins[0];
        Assert.True(plugin.Assemblies.Count >= 2, $"Expected at least 2 assemblies but got {plugin.Assemblies.Count}: [{string.Join(", ", plugin.Assemblies.Select(assembly => assembly.GetName().Name))}]");
        Assert.Contains(plugin.Assemblies, assembly => assembly.GetName().Name == "MyCompany.SamplePlugin1");
        Assert.Contains(plugin.Assemblies, assembly => assembly.GetName().Name == "MyCompany.SamplePlugin1.HomeBlaze");
        Assert.Contains(plugin.Assemblies, assembly => assembly.GetName().Name == "Bogus");
    }

    [Fact]
    public async Task WhenLoadingFromFolderFeed_ThenPackageDirectoriesPointToTheUnpackedPackages()
    {
        // Arrange
        var pluginsFolder = FindPluginsFolder();
        var options = CreateOptions(pluginsFolder);

        using var loader = new NuGetPluginLoader(options);

        // Act
        var result = await loader.LoadPluginsAsync(
            [new NuGetPluginReference("MyCompany.SamplePlugin1.HomeBlaze", "1.0.0")],
            CancellationToken.None);

        // Assert
        Assert.True(result.Success, string.Join(", ", result.Failures.Select(failure => failure.Reason)));
        var plugin = Assert.Single(result.LoadedPlugins);
        Assert.True(HoldsNuspec(plugin.PackageDirectory, "MyCompany.SamplePlugin1.HomeBlaze"));

        var isolatedDependency = Assert.Single(plugin.Dependencies, dependency => dependency.PackageName == "MyCompany.SamplePlugin1");
        Assert.Equal(NuGetDependencyClassification.Isolated, isolatedDependency.Classification);
        Assert.True(HoldsNuspec(isolatedDependency.PackageDirectory, "MyCompany.SamplePlugin1"));

        var hostDependencies = plugin.Dependencies.Where(dependency => dependency.Classification == NuGetDependencyClassification.Host).ToList();
        Assert.NotEmpty(hostDependencies);
        Assert.All(hostDependencies, dependency => Assert.Null(dependency.PackageDirectory));

        static bool HoldsNuspec(string? directory, string packageName) =>
            directory is not null && Directory.EnumerateFiles(directory, "*.nuspec").Any(file =>
                string.Equals(Path.GetFileName(file), packageName + ".nuspec", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task WhenLoadingFromFolderFeed_ThenCanDiscoverSampleDeviceType()
    {
        // Arrange
        var pluginsFolder = FindPluginsFolder();
        var options = CreateOptions(pluginsFolder);

        using var loader = new NuGetPluginLoader(options);

        await loader.LoadPluginsAsync(
            [new NuGetPluginReference("MyCompany.SamplePlugin1.HomeBlaze", "1.0.0")],
            CancellationToken.None);

        // Act
        var sampleDeviceTypes = loader.GetTypes(type => type.Name == "SampleDevice1").ToList();

        // Assert
        Assert.Single(sampleDeviceTypes);
        Assert.Equal("MyCompany.SamplePlugin1", sampleDeviceTypes[0].Namespace);
    }

    [Fact]
    public async Task WhenVerifyingReferencesOfTheSamplePlugin_ThenItLoads()
    {
        // Arrange
        var pluginsFolder = FindPluginsFolder();
        var options = CreateOptions(pluginsFolder);
        options.VerifyReferences = true;

        using var loader = new NuGetPluginLoader(options);

        // Act
        var result = await loader.LoadPluginsAsync(
            [new NuGetPluginReference("MyCompany.SamplePlugin1.HomeBlaze", "1.0.0")],
            CancellationToken.None);

        // Assert
        Assert.True(result.Success, string.Join(", ", result.Failures.Select(failure => failure.Reason)));
    }

    public void Dispose()
    {
        if (Directory.Exists(_cacheDir))
        {
            try { Directory.Delete(_cacheDir, true); } catch { }
        }
    }

    private NuGetPluginLoaderOptions CreateOptions(string pluginsFolder)
    {
        return new NuGetPluginLoaderOptions
        {
            Feeds =
            [
                new NuGetFeed("local", pluginsFolder),
                NuGetFeed.NuGetOrg,
            ],
            CacheDirectory = _cacheDir,
            HostDependencies = HostDependencyResolver.FromDepsJson(),
        };
    }

    private static string FindPluginsFolder() => IntegrationTestHelper.FindPluginsFolder();
}
