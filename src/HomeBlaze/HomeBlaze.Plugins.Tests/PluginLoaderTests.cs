using HomeBlaze.Plugins.Models;
using HomeBlaze.Plugins.StaticAssets;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace HomeBlaze.Plugins.Tests;

public class PluginLoaderTests
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task WhenThePluginLoaderIsDisposed_ThenItsPluginsAreRemovedFromTheRegistry()
    {
        // Arrange
        var registry = new PluginStaticAssets(NullLogger<PluginStaticAssets>.Instance);
        var configuration = new PluginConfiguration
        {
            Feeds = [new PluginFeedEntry { Name = "local", Url = FindPluginsFolder() }, new PluginFeedEntry { Name = "nuget.org", Url = "https://api.nuget.org/v3/index.json" }],
            Plugins = [new PluginEntry { PackageName = "MyCompany.SamplePlugin1.HomeBlaze", Version = "1.0.0" }],
        };
        using var loader = new PluginLoader(configuration, NullLoggerFactory.Instance, registry);

        // Act
        var result = await loader.LoadPluginsAsync(CancellationToken.None);
        var foundWhileLoaded = registry.TryGetDirectory("MyCompany.SamplePlugin1.HomeBlaze", out _);
        loader.Dispose();
        var foundAfterDispose = registry.TryGetDirectory("MyCompany.SamplePlugin1.HomeBlaze", out _);

        // Assert
        Assert.True(result!.Success, string.Join(", ", result.Failures.Select(failure => failure.Reason)));
        Assert.True(foundWhileLoaded);
        Assert.False(foundAfterDispose);
    }

    [Fact]
    public async Task WhenTheCacheFolderIsALocalFeedFolder_ThenLoadingThrowsAndKeepsTheFeed()
    {
        // Arrange
        var feed = Path.Combine(Path.GetTempPath(), "plugin-loader-feed-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(feed, "Package", "1.0.0"));
        File.WriteAllText(Path.Combine(feed, "Package", "1.0.0", "Package.nuspec"), "x");
        File.WriteAllText(Path.Combine(feed, PluginCacheMarker.FileName), string.Empty);
        try
        {
            using var loader = CreateLoader(new PluginConfiguration
            {
                Feeds = [new PluginFeedEntry { Name = "local", Url = feed }],
                CacheDirectory = feed,
            });

            // Act & Assert
            await Assert.ThrowsAsync<InvalidOperationException>(() => loader.LoadPluginsAsync(CancellationToken.None));
            Assert.Null(loader.Loader);
            Assert.True(Directory.Exists(Path.Combine(feed, "Package", "1.0.0")));
        }
        finally
        {
            Directory.Delete(feed, recursive: true);
        }
    }

    [Fact]
    public async Task WhenAClearWasRequested_ThenLoadingClearsTheCacheFirstAndKeepsTheFeed()
    {
        // Arrange
        var root = Path.Combine(Path.GetTempPath(), "plugin-loader-clear-" + Guid.NewGuid().ToString("N"));
        var feed = Path.Combine(root, "Plugins");
        var cache = Path.Combine(feed, "Cache");
        Directory.CreateDirectory(Path.Combine(cache, "Package", "1.0.0"));
        File.WriteAllText(Path.Combine(cache, "Package", "1.0.0", "Package.nuspec"), "x");
        File.WriteAllText(Path.Combine(feed, "Package.1.0.0.nupkg"), "x");
        PluginCacheMarker.Request(cache);
        try
        {
            using var loader = CreateLoader(new PluginConfiguration
            {
                Feeds = [new PluginFeedEntry { Name = "local", Url = feed }],
                CacheDirectory = cache,
            });

            // Act
            await loader.LoadPluginsAsync(CancellationToken.None);

            // Assert
            Assert.False(Directory.Exists(Path.Combine(cache, "Package", "1.0.0")));
            Assert.False(File.Exists(Path.Combine(cache, PluginCacheMarker.FileName)));
            Assert.True(File.Exists(Path.Combine(feed, "Package.1.0.0.nupkg")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static PluginLoader CreateLoader(PluginConfiguration configuration) =>
        new(configuration, NullLoggerFactory.Instance, new PluginStaticAssets(NullLogger<PluginStaticAssets>.Instance));

    private static string FindPluginsFolder()
    {
        var directory = Path.GetDirectoryName(typeof(PluginLoaderTests).Assembly.Location)!;
        while (directory != null)
        {
            var pluginsPath = Path.Combine(directory, "HomeBlaze", "Plugins");
            if (File.Exists(Path.Combine(pluginsPath, "MyCompany.SamplePlugin1.HomeBlaze.1.0.0.nupkg")))
            {
                return pluginsPath;
            }

            directory = Path.GetDirectoryName(directory);
        }

        throw new InvalidOperationException("Could not find Plugins folder. Build the solution first.");
    }
}
