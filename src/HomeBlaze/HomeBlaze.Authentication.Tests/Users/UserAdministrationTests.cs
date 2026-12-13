using HomeBlaze.Authentication.Users;
using HomeBlaze.Authorization;
using Namotion.Interceptor.Authorization;
using Xunit;
using AuthorizationSubject = HomeBlaze.Authorization.Authorization;

namespace HomeBlaze.Authentication.Tests.Users;

public class UserAdministrationTests
{
    [Fact]
    public async Task WhenAPersonWithoutTheFlagWithAdministerOnUsersAddsAUser_ThenItIsRefused()
    {
        // Arrange
        await using var graph = await AuthenticationTestGraph.CreateAsync();
        await graph.RoleStore.SaveRoleAsync(null, null, UserManagerRole(), null, CancellationToken.None);
        await graph.AddPersonAsync("manager", ["usermanager"]);
        var administration = graph.AdministrationAs(graph.UserStore.GetUserId("manager"));

        // Act
        var result = await administration.AddUserAsync("guest", null, [BuiltInRoles.ReaderName], CancellationToken.None);

        // Assert
        Assert.False(result.Succeeded);
        Assert.Equal(UserChangeRules.AdministratorRefusal, result.Error);
        Assert.Null(result.InitialPassword);
        Assert.Null(graph.UserStore.GetUserId("guest"));
    }

    [Fact]
    public async Task WhenAPersonWithoutTheFlagRunsSetAdministratorOnThemselves_ThenItIsRefused()
    {
        // Arrange
        await using var graph = await AuthenticationTestGraph.CreateAsync();
        await graph.RoleStore.SaveRoleAsync(null, null, UserManagerRole(), null, CancellationToken.None);
        await graph.AddPersonAsync("manager", ["usermanager"]);
        await graph.AddUserAsync("kid", [BuiltInRoles.ReaderName]);
        var administration = graph.AdministrationAs(graph.UserStore.GetUserId("manager"));

        // Act
        var own = await administration.SetAdministratorAsync("manager", true, CancellationToken.None);
        var kid = await administration.SetAdministratorAsync("kid", true, CancellationToken.None);

        // Assert
        Assert.Equal(UserChangeRules.AdministratorRefusal, own.Error);
        Assert.Equal(UserChangeRules.AdministratorRefusal, kid.Error);
        Assert.False(graph.Authorization.Users["manager"].IsAdministrator);
        Assert.False(graph.Authorization.Users["kid"].IsAdministrator);
    }

    [Fact]
    public async Task WhenAnAdministratorAssignsAnyRole_ThenItSucceeds()
    {
        // Arrange
        await using var graph = await AuthenticationTestGraph.CreateAsync();
        await graph.RoleStore.SaveRoleAsync(null, null, KidRole(), null, CancellationToken.None);
        await graph.RoleStore.SaveRoleAsync(null, null, new AuthorizationRole { Name = "garden", Includes = [BuiltInRoles.ReaderName] }, null, CancellationToken.None);
        await graph.AddAdministratorAsync("boss", ["kid"]);
        await graph.AddUserAsync("peer", ["kid"]);
        var administration = graph.AdministrationAs(graph.UserStore.GetUserId("boss"));

        // Act
        var added = await administration.AddUserAsync("guest", null, [BuiltInRoles.OperatorName, "garden"], CancellationToken.None);
        var rolesSet = await administration.SetRolesAsync("peer", [BuiltInRoles.OperatorName], CancellationToken.None);
        var reset = await administration.ResetPasswordAsync("peer", CancellationToken.None);

        // Assert
        Assert.True(added.Succeeded, added.Error);
        Assert.Equal(["garden", BuiltInRoles.OperatorName], graph.UserStore.GetRoles(graph.UserStore.GetUserId("guest")!));
        Assert.True(rolesSet.Succeeded, rolesSet.Error);
        Assert.Equal([BuiltInRoles.OperatorName], graph.UserStore.GetRoles(graph.UserStore.GetUserId("peer")!));
        Assert.True(reset.Succeeded, reset.Error);
    }

    [Fact]
    public async Task WhenAPersonWithoutTheFlagIsAllowedEveryActionOnUsers_ThenEveryUserChangeIsRefused()
    {
        // Arrange
        await using var graph = await AuthenticationTestGraph.CreateAsync();
        await graph.RoleStore.SaveRoleAsync(null, null, UserManagerRole(), null, CancellationToken.None);
        await graph.AddPersonAsync("manager", ["usermanager"]);
        await graph.AddUserAsync("kid", [BuiltInRoles.ReaderName]);
        var administration = graph.AdministrationAs(graph.UserStore.GetUserId("manager"));

        // Act
        var rolesSet = await administration.SetRolesAsync("kid", [BuiltInRoles.OperatorName], CancellationToken.None);
        var locked = await administration.SetLockedAsync("kid", true, CancellationToken.None);
        var admin = await administration.ResetPasswordAsync("admin", CancellationToken.None);
        var unknown = await administration.RemoveAsync("ghost", CancellationToken.None);

        // Assert
        Assert.Equal(UserChangeRules.AdministratorRefusal, rolesSet.Error);
        Assert.Equal(UserChangeRules.AdministratorRefusal, locked.Error);
        Assert.Equal(UserChangeRules.AdministratorRefusal, admin.Error);
        Assert.Equal(UserChangeRules.AdministratorRefusal, unknown.Error);
        Assert.Equal([BuiltInRoles.ReaderName], graph.UserStore.GetRoles(graph.UserStore.GetUserId("kid")!));
        Assert.False(graph.Authorization.Users["kid"].IsLocked);
    }

    /// <summary>A role that allows every action on users and on adding them, which only the flag makes administration.</summary>
    internal static AuthorizationRole UserManagerRole() => new()
    {
        Name = "usermanager",
        Includes = [BuiltInRoles.OperatorName],
        Allow =
        [
            new PermissionRule { Types = [typeof(User).FullName!], Actions = AuthorizationActions.All },
            new PermissionRule { Types = [typeof(AuthorizationSubject).FullName!], Paths = ["**/AddUser"], Actions = AuthorizationActions.All }
        ]
    };

    private static AuthorizationRole KidRole() => new()
    {
        Name = "kid",
        Includes = [BuiltInRoles.OperatorName],
        Deny = [new PermissionRule { Paths = ["Heating/**"], Actions = [PermissionAction.Write] }]
    };
}
