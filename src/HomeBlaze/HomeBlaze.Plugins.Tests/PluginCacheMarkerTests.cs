using Xunit;

namespace HomeBlaze.Plugins.Tests;

public sealed class PluginCacheMarkerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "plugin-cache-marker-" + Guid.NewGuid().ToString("N"));

    public PluginCacheMarkerTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        Directory.Delete(_root, recursive: true);
    }

    private string CreateCacheWithPackage()
    {
        var cache = Path.Combine(_root, "cache");
        Directory.CreateDirectory(Path.Combine(cache, "Package.1.0.0"));
        File.WriteAllText(Path.Combine(cache, "Package.1.0.0", "a.dll"), "x");
        return cache;
    }

    [Fact]
    public void WhenNoMarkerExists_ThenClearIfRequestedKeepsTheCache()
    {
        // Arrange
        var cache = CreateCacheWithPackage();

        // Act
        var cleared = PluginCacheMarker.ClearIfRequested(cache);

        // Assert
        Assert.False(cleared);
        Assert.True(Directory.Exists(Path.Combine(cache, "Package.1.0.0")));
    }

    [Fact]
    public void WhenAClearWasRequested_ThenClearIfRequestedEmptiesTheCache()
    {
        // Arrange
        var cache = CreateCacheWithPackage();
        PluginCacheMarker.Request(cache);

        // Act
        var cleared = PluginCacheMarker.ClearIfRequested(cache);

        // Assert
        Assert.True(cleared);
        Assert.Empty(Directory.GetFileSystemEntries(cache));
    }

    [Fact]
    public void WhenClearIfRequestedRunsASecondTimeForTheSameFolder_ThenItDoesNothing()
    {
        // Arrange
        var cache = CreateCacheWithPackage();
        PluginCacheMarker.Request(cache);
        PluginCacheMarker.ClearIfRequested(cache);
        Directory.CreateDirectory(Path.Combine(cache, "Package.2.0.0"));
        PluginCacheMarker.Request(cache);

        // Act
        var cleared = PluginCacheMarker.ClearIfRequested(cache);

        // Assert
        Assert.False(cleared);
        Assert.True(Directory.Exists(Path.Combine(cache, "Package.2.0.0")));
    }

    [Fact]
    public void WhenAnEntryCannotBeDeleted_ThenClearIfRequestedReturnsFalseAndKeepsTheMarker()
    {
        // Arrange
        var cache = CreateCacheWithPackage();
        PluginCacheMarker.Request(cache);

        // Act
        var cleared = PluginCacheMarker.ClearIfRequested(
            cache,
            Directory.Move,
            _ => throw new IOException("in use"));

        // Assert
        Assert.False(cleared);
        Assert.True(File.Exists(Path.Combine(cache, PluginCacheMarker.FileName)));
        var packageFolder = Path.Combine(cache, "Package.1.0.0");
        Assert.False(Directory.Exists(packageFolder) && !File.Exists(Path.Combine(packageFolder, "a.dll")));
    }

    [Theory]
    [InlineData("Plugins", "Plugins")]
    [InlineData("Plugins/", "Plugins")]
    [InlineData("", "Plugins")]
    public void WhenTheCacheFolderIsOrContainsAFeedFolder_ThenItThrows(string cacheRelative, string feedRelative)
    {
        // Arrange
        var cache = Path.Combine(_root, cacheRelative);
        var feed = Path.Combine(_root, feedRelative);

        // Act & Assert
        var exception = Assert.Throws<InvalidOperationException>(() => PluginCacheMarker.ThrowIfFeedFolder(cache, [feed]));
        Assert.StartsWith("The plugin cache folder must not be a feed folder or contain one", exception.Message);
    }

    [Theory]
    [InlineData("PluginsCache", "Plugins")]
    [InlineData("Plugins/Cache", "Plugins")]
    public void WhenTheCacheFolderIsBesideOrInsideAFeedFolder_ThenItIsAllowed(string cacheRelative, string feedRelative)
    {
        // Arrange
        var cache = Path.Combine(_root, cacheRelative);
        var feed = Path.Combine(_root, feedRelative);

        // Act & Assert
        PluginCacheMarker.ThrowIfFeedFolder(cache, [feed]);
    }
}
