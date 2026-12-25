using HomeBlaze.Plugins.Models;
using HomeBlaze.Plugins.StaticAssets;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace HomeBlaze.Plugins.Tests.StaticAssets;

public class PluginStaticAssetsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "PluginStaticAssetsTests_" + Guid.NewGuid().ToString("N"));

    private PluginStaticAssets CreateRegistry() => new(NullLogger<PluginStaticAssets>.Instance);

    private string CreatePackage(string name, bool withStaticWebAssets, params string[] files)
    {
        var packageDirectory = Path.Combine(_root, name);
        Directory.CreateDirectory(packageDirectory);
        if (withStaticWebAssets)
        {
            var assetsDirectory = Path.Combine(packageDirectory, "staticwebassets");
            Directory.CreateDirectory(assetsDirectory);
            foreach (var file in files)
            {
                File.WriteAllText(Path.Combine(assetsDirectory, file), "content");
            }
        }

        return packageDirectory;
    }

    [Fact]
    public void WhenAPackageIsAdded_ThenItsDirectoryIsFound()
    {
        // Arrange
        var registry = CreateRegistry();
        var packageDirectory = CreatePackage("P", true, "a.css");

        // Act
        using var handle = registry.Add("P", packageDirectory);
        var found = registry.TryGetDirectory("P", out var directory);

        // Assert
        Assert.True(found);
        Assert.Equal(Path.Combine(packageDirectory, "staticwebassets"), directory);
    }

    [Fact]
    public void WhenTheHandleIsDisposed_ThenThePackageIsGone()
    {
        // Arrange
        var registry = CreateRegistry();
        var handle = registry.Add("P", CreatePackage("P", true, "a.css"));

        // Act
        handle.Dispose();

        // Assert
        Assert.False(registry.TryGetDirectory("P", out _));
        Assert.Empty(registry.StyleSheets);
    }

    [Fact]
    public void WhenADisposedHandleIsDisposedAgain_ThenTheReAddedPackageStays()
    {
        // Arrange
        var registry = CreateRegistry();
        var packageDirectory = CreatePackage("P", true, "P.bundle.scp.css");
        var staleHandle = registry.Add("P", packageDirectory);
        staleHandle.Dispose();
        using var handle = registry.Add("P", packageDirectory);

        // Act
        staleHandle.Dispose();

        // Assert
        Assert.True(registry.TryGetDirectory("P", out _));
        Assert.Equal(["_content/P/P.bundle.scp.css"], registry.StyleSheets.ToArray());
    }

    [Theory]
    [InlineData("P")]
    [InlineData("p")]
    public void WhenTheSameNameIsAddedTwice_ThenItThrows(string secondName)
    {
        // Arrange
        var registry = CreateRegistry();
        using var handle = registry.Add("P", CreatePackage("P", true, "a.css"));
        var otherDirectory = CreatePackage("Other", true, "a.css");

        // Act & Assert
        Assert.Throws<InvalidOperationException>(() => registry.Add(secondName, otherDirectory));
    }

    [Fact]
    public void WhenAPackageHasAStyleBundle_ThenItsStyleSheetIsListed()
    {
        // Arrange
        var registry = CreateRegistry();
        var packageDirectory = CreatePackage("P", true, "P.abc123.bundle.scp.css", "other.css");

        // Act
        using var handle = registry.Add("P", packageDirectory);

        // Assert
        Assert.Equal(["_content/P/P.abc123.bundle.scp.css"], registry.StyleSheets.ToArray());
    }

    [Fact]
    public void WhenAPackageHasNoStaticFiles_ThenNothingIsRegistered()
    {
        // Arrange
        var registry = CreateRegistry();
        var packageDirectory = CreatePackage("P", false);

        // Act
        using var handle = registry.Add("P", packageDirectory);

        // Assert
        Assert.False(registry.TryGetDirectory("P", out _));
        Assert.Empty(registry.StyleSheets);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task WhenThePluginLoaderIsDisposed_ThenItsPluginsAreRemovedFromTheRegistry()
    {
        // Arrange
        var registry = CreateRegistry();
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

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            try { Directory.Delete(_root, true); } catch { }
        }
    }

    private static string FindPluginsFolder()
    {
        var directory = Path.GetDirectoryName(typeof(PluginStaticAssetsTests).Assembly.Location)!;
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
