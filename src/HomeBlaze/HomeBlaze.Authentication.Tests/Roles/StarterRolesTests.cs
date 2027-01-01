using HomeBlaze.Authorization;
using HomeBlaze.Authentication.Roles;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor.Authorization;
using Xunit;

namespace HomeBlaze.Authentication.Tests.Roles;

public class StarterRolesTests
{
    private static readonly string[] StarterNames = ["page-editor", "no-page-editing", "agent-chat", "log-reader", "security-auditor"];

    [Fact]
    public async Task WhenNoCustomRoleExists_ThenTheFiveStarterRolesAreSaved()
    {
        // Arrange
        await using var graph = await AuthenticationTestGraph.CreateAsync();

        // Act
        await StarterRoles.SeedAsync(graph.RoleStore, NullLogger.Instance, CancellationToken.None);

        // Assert
        Assert.Equal(StarterNames.Order(), (await graph.GetStoredRoleNamesAsync()).Order());
        Assert.All(StarterNames, name => Assert.True(graph.Authorization.Roles.ContainsKey(name)));
    }

    [Fact]
    public async Task WhenACustomRoleExists_ThenNoStarterRoleIsAdded()
    {
        // Arrange
        await using var graph = await AuthenticationTestGraph.CreateAsync();
        await graph.RoleStore.SaveRoleAsync(null, null, new AuthorizationRole { Name = "family" }, null, CancellationToken.None);

        // Act
        await StarterRoles.SeedAsync(graph.RoleStore, NullLogger.Instance, CancellationToken.None);

        // Assert
        Assert.Equal(["family"], await graph.GetStoredRoleNamesAsync());
    }

    [Fact]
    public async Task WhenStarterRolesAreSeeded_ThenEveryOneCompilesWithoutError()
    {
        // Arrange
        await using var graph = await AuthenticationTestGraph.CreateAsync();

        // Act
        await StarterRoles.SeedAsync(graph.RoleStore, NullLogger.Instance, CancellationToken.None);

        // Assert
        Assert.All(StarterNames, name => Assert.Null(graph.AuthorizationService.GetPolicy([name], PrincipalKind.Person).Error));
    }
}
