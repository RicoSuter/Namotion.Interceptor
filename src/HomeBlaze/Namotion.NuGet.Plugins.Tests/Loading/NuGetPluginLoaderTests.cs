using Xunit;

using Namotion.NuGet.Plugins.Configuration;
using Namotion.NuGet.Plugins.Loading;

namespace Namotion.NuGet.Plugins.Tests.Loading;

public class NuGetPluginLoaderTests
{
    [Fact]
    public void WhenCreatingLoader_ThenDoesNotThrow()
    {
        // Act
        using var loader = new NuGetPluginLoader(new NuGetPluginLoaderOptions
        {
            Feeds = [NuGetFeed.NuGetOrg]
        });

        // Assert
        Assert.Empty(loader.LoadedPlugins);
    }

    [Fact]
    public async Task WhenPluginsAreRequestedTwiceInAnyCasing_ThenTheCallThrowsAndNamesEachOfThemOnce()
    {
        // Arrange -- the canceled token stops the call at its first feed access, which the check must precede
        using var loader = new NuGetPluginLoader(new NuGetPluginLoaderOptions());

        // Act
        var exception = await Assert.ThrowsAsync<ArgumentException>(() => loader.LoadPluginsAsync(
            [
                new NuGetPluginReference("First", "1.0.0"),
                new NuGetPluginReference("Second", "1.0.0"),
                new NuGetPluginReference("Third", "1.0.0"),
                new NuGetPluginReference("First", "1.0.0"),
                new NuGetPluginReference("third", "2.0.0"),
                new NuGetPluginReference("THIRD")
            ],
            new CancellationToken(canceled: true)));

        // Assert
        Assert.StartsWith("A plugin can be requested only once per call, ignoring casing. Requested more than once: First, Third.", exception.Message);
        Assert.Equal("plugins", exception.ParamName);
        Assert.Empty(loader.LoadedPlugins);
    }

    [Fact]
    public async Task WhenUnloadingUnknownPlugin_ThenReturnsFalse()
    {
        // Arrange
        using var loader = new NuGetPluginLoader(new NuGetPluginLoaderOptions
        {
            Feeds = [NuGetFeed.NuGetOrg],
            HostDependencies = HostDependencyResolver.FromDepsJson()
        });

        var result = await loader.LoadPluginsAsync(
            [new NuGetPluginReference("Humanizer.Core", "2.14.1")],
            CancellationToken.None);

        // Act — unload a plugin that was loaded, then try again (should be false)
        var plugin = result.LoadedPlugins[0];
        Assert.True(loader.UnloadPlugin(plugin));
        var secondAttempt = loader.UnloadPlugin(plugin);

        // Assert
        Assert.False(secondAttempt);
    }

    [Fact]
    public async Task WhenThePluginJsonOfAPluginIsNoJsonObject_ThenEveryPluginOfTheCallStillLoads()
    {
        // Arrange
        var directory = Directory.CreateTempSubdirectory("NuGetPluginLoaderTests_");
        try
        {
            var feedDirectory = directory.CreateSubdirectory("feed").FullName;
            TestPackageWriter.Write(feedDirectory, "HealthyPlugin", "1.0.0", null);
            TestPackageWriter.Write(feedDirectory, "ArrayManifestPlugin", "1.0.0", null);
            TestPackageWriter.AddFile(feedDirectory, "ArrayManifestPlugin", "1.0.0", "plugin.json", "[]");
            using var loader = new NuGetPluginLoader(new NuGetPluginLoaderOptions
            {
                Feeds = [new NuGetFeed("local", feedDirectory)],
                CacheDirectory = Path.Combine(directory.FullName, "cache")
            });

            // Act
            var result = await loader.LoadAsync("HealthyPlugin", "ArrayManifestPlugin");

            // Assert
            result.AssertSuccess();
            Assert.Equal(["HealthyPlugin", "ArrayManifestPlugin"], result.LoadedPlugins.Select(plugin => plugin.PackageName));
            Assert.Null(result.LoadedPlugins[1].PluginManifest);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void WhenDisposing_ThenUnloadsAllPlugins()
    {
        // Arrange
        var loader = new NuGetPluginLoader(new NuGetPluginLoaderOptions());

        // Act & Assert -- should not throw
        loader.Dispose();
        loader.Dispose(); // double dispose safe
    }
}
