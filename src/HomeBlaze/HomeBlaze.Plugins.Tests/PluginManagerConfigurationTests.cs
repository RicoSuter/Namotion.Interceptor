using HomeBlaze.Plugins.StaticAssets;
using HomeBlaze.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace HomeBlaze.Plugins.Tests;

public class PluginManagerConfigurationTests
{
    [Fact]
    public void WhenThePluginManagerIsSavedAgain_ThenTheCacheFolderIsKept()
    {
        // Arrange
        var json = $$"""
            {
              "$type": "{{typeof(PluginManager).FullName}}",
              "feeds": [ { "name": "local", "url": "/data/Plugins" } ],
              "cacheDirectory": "/data/Plugins/Cache",
              "plugins": []
            }
            """;
        var serializer = CreateSerializer();

        // Act
        var manager = Assert.IsType<PluginManager>(serializer.Deserialize(json));
        var savedJson = serializer.Serialize(manager);

        // Assert
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(savedJson));
        Assert.Equal("/data/Plugins/Cache", PluginConfiguration.LoadFrom(stream).CacheDirectory);
    }

    private static ConfigurableSubjectSerializer CreateSerializer()
    {
        var services = new ServiceCollection()
            .AddSingleton(new PluginLoader(null, NullLoggerFactory.Instance, new PluginStaticAssets(NullLogger<PluginStaticAssets>.Instance)))
            .BuildServiceProvider();
        var typeProvider = new TypeProvider();
        typeProvider.AddTypes([typeof(PluginManager)]);
        return new ConfigurableSubjectSerializer(typeProvider, services);
    }
}
