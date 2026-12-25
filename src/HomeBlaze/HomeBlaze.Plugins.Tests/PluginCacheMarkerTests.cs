using Microsoft.Extensions.Logging.Abstractions;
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
    public void WhenAnotherProcessedCacheLiesInsideTheFolder_ThenClearIfRequestedKeepsTheMarkerAndTheContent()
    {
        // Arrange
        var plugins = Path.Combine(_root, "Plugins");
        var innerCache = Path.Combine(plugins, "Cache");
        Directory.CreateDirectory(Path.Combine(innerCache, "Package.1.0.0"));
        PluginCacheMarker.ClearIfRequested(innerCache, NullLogger.Instance);
        PluginCacheMarker.Request(plugins);

        // Act
        var cleared = PluginCacheMarker.ClearIfRequested(plugins, NullLogger.Instance);

        // Assert
        Assert.False(cleared);
        Assert.True(Directory.Exists(Path.Combine(innerCache, "Package.1.0.0")));
        Assert.True(File.Exists(Path.Combine(plugins, PluginCacheMarker.FileName)));
    }

    [Fact]
    public void WhenNoMarkerExists_ThenClearIfRequestedKeepsTheCache()
    {
        // Arrange
        var cache = CreateCacheWithPackage();

        // Act
        var cleared = PluginCacheMarker.ClearIfRequested(cache, NullLogger.Instance);

        // Assert
        Assert.False(cleared);
        Assert.True(Directory.Exists(Path.Combine(cache, "Package.1.0.0")));
    }

    [Fact]
    public void WhenAClearWasRequested_ThenClearIfRequestedEmptiesTheCache()
    {
        // Arrange
        var cache = CreateCacheWithPackage();
        var looseFile = Path.Combine(cache, "loose.txt");
        File.WriteAllText(looseFile, "x");
        PluginCacheMarker.Request(cache);

        // Act
        var cleared = PluginCacheMarker.ClearIfRequested(cache, NullLogger.Instance);

        // Assert
        Assert.True(cleared);
        Assert.Equal([looseFile], Directory.GetFileSystemEntries(cache));
    }

    [Fact]
    public void WhenClearIfRequestedRunsASecondTimeForTheSameFolder_ThenItDoesNothing()
    {
        // Arrange
        var cache = CreateCacheWithPackage();
        PluginCacheMarker.ClearIfRequested(cache, NullLogger.Instance);
        PluginCacheMarker.Request(cache);

        // Act
        var cleared = PluginCacheMarker.ClearIfRequested(cache + Path.DirectorySeparatorChar, NullLogger.Instance);

        // Assert
        Assert.False(cleared);
        Assert.True(Directory.Exists(Path.Combine(cache, "Package.1.0.0")));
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
            NullLogger.Instance,
            Directory.Move,
            _ => throw new IOException("in use"));

        // Assert
        Assert.False(cleared);
        Assert.True(File.Exists(Path.Combine(cache, PluginCacheMarker.FileName)));
        Assert.False(Directory.Exists(Path.Combine(cache, "Package.1.0.0")));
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

    [Fact]
    public void WhenTheCacheFolderIsAFilesystemRoot_ThenItThrows()
    {
        // Arrange
        var root = Path.GetPathRoot(_root)!;

        // Act & Assert
        var exception = Assert.Throws<InvalidOperationException>(() => PluginCacheMarker.ThrowIfFeedFolder(root, []));
        Assert.StartsWith("The plugin cache folder must not be a filesystem root", exception.Message);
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
