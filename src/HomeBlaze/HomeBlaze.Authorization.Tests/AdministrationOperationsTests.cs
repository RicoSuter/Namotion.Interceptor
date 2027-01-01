using System.ComponentModel;
using System.Reflection;
using HomeBlaze.Abstractions.Attributes;
using Xunit;

namespace HomeBlaze.Authorization.Tests;

public class AdministrationOperationsTests
{
    public static TheoryData<Type, string> Operations => new()
    {
        { typeof(HomeBlaze.Storage.FluentStorageContainer), "CreateAsync" },
        { typeof(HomeBlaze.Storage.FluentStorageContainer), "CreateMarkdownFileAsync" },
        { typeof(HomeBlaze.Storage.VirtualFolder), "CreateAsync" },
        { typeof(HomeBlaze.Storage.VirtualFolder), "CreateMarkdownFileAsync" },
        { typeof(HomeBlaze.AI.Agents.LlmAgent), "RunNow" },
        { typeof(HomeBlaze.Plugins.NuGetPluginProvider), "AddPluginAsync" },
        { typeof(HomeBlaze.Plugins.NuGetPluginProvider), "RetryAsync" },
        { typeof(HomeBlaze.Plugins.NuGetPluginProvider), "ClearCache" },
        { typeof(HomeBlaze.Plugins.Plugin), "RemovePluginAsync" },
        { typeof(HomeBlaze.Installation.HomeBlazeInstallation), "ShutDown" },
        { typeof(HomeBlaze.Installation.HomeBlazeClient), "RenameAsync" },
        { typeof(HomeBlaze.Installation.HomeBlazeClient), "ForgetAsync" },
        { typeof(HomeBlaze.Installation.HomeBlazeCircuit), "RenameAsync" },
        { typeof(HomeBlaze.OpcUa.OpcUaServer), "StartAsync" },
        { typeof(HomeBlaze.OpcUa.OpcUaClient), "StartAsync" },
        { typeof(User), "CreateKeyAsync" },
        { typeof(User), "RevokeKeyAsync" },
        { typeof(Authorization), "AddRoleAsync" },
        { typeof(Role), "RenameAsync" },
        { typeof(Role), "DeleteAsync" }
    };

    [Theory]
    [MemberData(nameof(Operations))]
    public void WhenAnOperationChangesWhatTheApplicationIs_ThenItRequiresAdministration(Type type, string methodName)
    {
        // Arrange
        var method = type.GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Single(candidate => candidate.Name == methodName && candidate.GetCustomAttribute<OperationAttribute>() is not null);

        // Act
        var attribute = method.GetCustomAttribute<OperationAttribute>()!;

        // Assert
        Assert.True(attribute.RequiresAdministration);
    }

    [Theory]
    [InlineData("ReplaceContentAsync")]
    [InlineData("ReplaceTextAsync")]
    public void WhenAnOperationRewritesTheTextOfAPage_ThenItIsNotListed(string methodName)
    {
        // Arrange
        var method = typeof(HomeBlaze.Storage.Files.MarkdownFile).GetMethod(methodName)!;

        // Act
        var browsable = method.GetCustomAttribute<BrowsableAttribute>();

        // Assert
        Assert.False(browsable?.Browsable ?? true);
        Assert.False(method.GetCustomAttribute<OperationAttribute>()!.RequiresUserInterface);
    }
}
