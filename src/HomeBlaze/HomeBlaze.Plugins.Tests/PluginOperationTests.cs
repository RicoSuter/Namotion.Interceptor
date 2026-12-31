using System.Reflection;
using HomeBlaze.Abstractions.Attributes;
using Xunit;

namespace HomeBlaze.Plugins.Tests;

public class PluginOperationTests
{
    [Theory]
    [InlineData(typeof(NuGetPluginProvider), nameof(NuGetPluginProvider.AddPluginAsync))]
    [InlineData(typeof(Plugin), nameof(Plugin.RemovePluginAsync))]
    [InlineData(typeof(NuGetPluginProvider), nameof(NuGetPluginProvider.ClearCache))]
    public void WhenAnOperationChangesThePlugins_ThenItRequiresConfirmation(Type type, string methodName)
    {
        // Act
        var attribute = type.GetMethod(methodName)!.GetCustomAttribute<OperationAttribute>();

        // Assert
        Assert.NotNull(attribute);
        Assert.True(attribute.RequiresConfirmation);
    }

    [Fact]
    public void WhenRemovingAPlugin_ThenTheOperationIsTheDeleteOperation()
    {
        // Act
        var attribute = typeof(Plugin).GetMethod(nameof(Plugin.RemovePluginAsync))!.GetCustomAttribute<OperationAttribute>();

        // Assert
        Assert.NotNull(attribute);
        Assert.Equal(OperationPurpose.Delete, attribute.Purpose);
    }
}
