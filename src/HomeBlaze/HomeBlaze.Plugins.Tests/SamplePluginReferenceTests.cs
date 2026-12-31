using HomeBlaze.Plugins.Models;
using HomeBlaze.Plugins.StaticAssets;
using HomeBlaze.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.NuGet.Plugins.Configuration;
using Namotion.NuGet.Plugins.Loading;
using Xunit;

namespace HomeBlaze.Plugins.Tests;

[Trait("Category", "Integration")]
public class SamplePluginReferenceTests : IDisposable
{
    private readonly string _cacheDirectory = Path.Combine(Path.GetTempPath(), "SamplePluginReferenceTests_" + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task WhenLoadingTheSamplePluginWithTheHostOptions_ThenItPassesTheReferenceCheck()
    {
        // Arrange
        var provider = new NuGetPluginProvider(new TypeProvider(), new PluginStaticAssets(NullLogger<PluginStaticAssets>.Instance), NullLoggerFactory.Instance)
        {
            Feeds = [new PluginFeedEntry { Name = "local", Url = FindPluginsFolder() }, new PluginFeedEntry { Name = "nuget.org", Url = "https://api.nuget.org/v3/index.json" }],
            CacheDirectory = _cacheDirectory,
        };
        var options = provider.CreateLoaderOptions(dataDirectory: null);
        options.HostDependencies = HostDependencyResolver.FromDepsJson();
        using var loader = new NuGetPluginLoader(options);

        // Act
        var result = await loader.LoadPluginsAsync([new NuGetPluginReference("MyCompany.SamplePlugin1.HomeBlaze", "1.0.0")], CancellationToken.None);

        // Assert
        Assert.True(options.VerifyReferences);
        Assert.True(result.Success, string.Join(", ", result.Failures.Select(failure => failure.Reason)));
    }

    public void Dispose()
    {
        if (Directory.Exists(_cacheDirectory))
        {
            try { Directory.Delete(_cacheDirectory, true); } catch { }
        }
    }

    private static string FindPluginsFolder()
    {
        var directory = Path.GetDirectoryName(typeof(SamplePluginReferenceTests).Assembly.Location)!;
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
