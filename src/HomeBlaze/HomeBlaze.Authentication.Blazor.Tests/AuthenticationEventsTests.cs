using HomeBlaze.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Testing;
using Xunit;

namespace HomeBlaze.Authentication.Blazor.Tests;

public class AuthenticationEventsTests
{
    [Fact]
    public async Task WhenUsersAndTheMcpKeyChange_ThenEachChangeIsLoggedWithItsActorButNoSecret()
    {
        // Arrange
        var logger = new RecordingLogger();
        await using var host = await AuthenticationTestHost.StartAsync(logger: logger);
        var administration = host.AdministrationAsAdmin;

        // Act
        var added = await administration.AddUserAsync("alice", null, [BuiltInRoles.ReaderName], CancellationToken.None);
        var locked = await administration.SetLockedAsync("alice", true, CancellationToken.None);
        var key = await administration.CreateMcpKeyAsync(CancellationToken.None);

        // Assert
        Assert.True(added.Succeeded, added.Error);
        Assert.True(locked.Succeeded, locked.Error);
        Assert.True(key.Succeeded, key.Error);
        var messages = logger.Entries.Select(entry => entry.Message).ToList();
        Assert.Contains($"The user alice was changed by admin: added with the roles {BuiltInRoles.ReaderName}.", messages);
        Assert.Contains("A setup code for alice was created by admin.", messages);
        Assert.Contains("The user alice was changed by admin: locked.", messages);
        Assert.Contains("The key of the MCP user was changed by admin: created.", messages);
        Assert.DoesNotContain(messages, message => message.Contains(added.SetupCode!, StringComparison.Ordinal));
        Assert.DoesNotContain(messages, message => message.Contains(key.McpKey!, StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenAPersonChangesRoles_ThenEachChangeIsLoggedWithTheirName()
    {
        // Arrange
        var logger = new RecordingLogger();
        await using var host = await AuthenticationTestHost.StartAsync(logger: logger);
        var roleStore = new RoleAdministration(
            host.Services.GetRequiredService<RoleStore>(), host.UserStore, () => host.UserStore.GetUserId(AdminSeeding.AdminUserName));

        // Act
        var saved = await roleStore.SaveRoleAsync(null, new AuthorizationRole { Name = "family", Includes = [BuiltInRoles.OperatorName] }, null, CancellationToken.None);
        var renamed = await roleStore.RenameRoleAsync("family", "household", CancellationToken.None);
        var deleted = await roleStore.DeleteRoleAsync("household", roleStore.GetConcurrencyStamp("household"), CancellationToken.None);

        // Assert
        Assert.True(saved.Succeeded, saved.Error);
        Assert.True(renamed.Succeeded, renamed.Error);
        Assert.True(deleted.Succeeded, deleted.Error);
        var messages = logger.Entries.Select(entry => entry.Message).ToList();
        Assert.Contains("The role family was changed by admin: created.", messages);
        Assert.Contains("The role household was changed by admin: renamed from family.", messages);
        Assert.Contains("The role household was changed by admin: deleted.", messages);
    }

    [Fact]
    public async Task WhenTheRoleStoreOfAScopeIsResolved_ThenItActsAsThePersonOfTheScope()
    {
        // Arrange
        await using var host = await AuthenticationTestHost.StartAsync();
        await using var scope = host.Services.CreateAsyncScope();

        // Act
        var roleStore = scope.ServiceProvider.GetRequiredService<IRoleStore>();

        // Assert
        Assert.IsType<RoleAdministration>(roleStore);
    }

    [Fact]
    public async Task WhenARoleIsChangedThroughTheStoreItself_ThenTheChangeIsLoggedWithoutAnActor()
    {
        // Arrange
        var logger = new RecordingLogger();
        await using var host = await AuthenticationTestHost.StartAsync(logger: logger);
        var roleStore = host.Services.GetRequiredService<RoleStore>();

        // Act
        var result = await roleStore.SaveRoleAsync(null, new AuthorizationRole { Name = "family", Includes = [BuiltInRoles.OperatorName] }, null, CancellationToken.None);

        // Assert
        Assert.True(result.Succeeded, result.Error);
        Assert.Contains("The role family was changed by unknown: created.", logger.Entries.Select(entry => entry.Message));
    }
}
