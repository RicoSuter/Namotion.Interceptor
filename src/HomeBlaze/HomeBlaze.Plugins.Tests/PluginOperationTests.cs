using System.Reflection;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Plugins.StaticAssets;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace HomeBlaze.Plugins.Tests;

public class PluginOperationTests
{
    [Fact]
    public void WhenAddingAPlugin_ThenTheOperationRequiresConfirmation()
    {
        // Act
        var attribute = typeof(NuGetPluginProvider).GetMethod(nameof(NuGetPluginProvider.AddPluginAsync))!.GetCustomAttribute<OperationAttribute>();

        // Assert
        Assert.NotNull(attribute);
        Assert.True(attribute.RequiresConfirmation);
    }

    [Fact]
    public void WhenRemovingAPlugin_ThenTheOperationIsTheDeleteOperationAndRequiresConfirmation()
    {
        // Act
        var attribute = typeof(Plugin).GetMethod(nameof(Plugin.RemovePluginAsync))!.GetCustomAttribute<OperationAttribute>();

        // Assert
        Assert.NotNull(attribute);
        Assert.Equal(OperationPurpose.Delete, attribute.Purpose);
        Assert.True(attribute.RequiresConfirmation);
    }

    private static PluginManager CreateManager(string? cacheDirectory) =>
        new(new PluginLoader(
            new PluginConfiguration { CacheDirectory = cacheDirectory },
            NullLoggerFactory.Instance,
            new PluginStaticAssets(NullLogger<PluginStaticAssets>.Instance)));

    [Fact]
    public void WhenClearingTheCacheWithoutACacheFolder_ThenItThrows()
    {
        // Arrange
        var manager = CreateManager(null);

        // Act & Assert
        var exception = Assert.Throws<InvalidOperationException>(() => manager.ClearCache());
        Assert.Equal("No plugin cache folder is configured.", exception.Message);
        Assert.False(manager.ClearCache_IsEnabled);
    }

    [Fact]
    public void WhenClearingTheCache_ThenTheMarkerIsWritten()
    {
        // Arrange
        var cache = Path.Combine(Path.GetTempPath(), "plugin-clear-" + Guid.NewGuid().ToString("N"));
        try
        {
            var manager = CreateManager(cache);

            // Act
            manager.ClearCache();

            // Assert
            Assert.True(manager.ClearCache_IsEnabled);
            Assert.True(File.Exists(Path.Combine(cache, PluginCacheMarker.FileName)));
        }
        finally
        {
            if (Directory.Exists(cache))
            {
                Directory.Delete(cache, recursive: true);
            }
        }
    }

    [Fact]
    public void WhenClearingTheCache_ThenTheOperationRequiresConfirmation()
    {
        // Act
        var attribute = typeof(PluginManager).GetMethod(nameof(PluginManager.ClearCache))!.GetCustomAttribute<OperationAttribute>();

        // Assert
        Assert.NotNull(attribute);
        Assert.True(attribute.RequiresConfirmation);
    }
}
