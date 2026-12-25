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
