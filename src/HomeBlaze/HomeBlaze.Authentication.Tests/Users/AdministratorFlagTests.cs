using HomeBlaze.Authentication.Data;
using HomeBlaze.Authorization;
using Xunit;

namespace HomeBlaze.Authentication.Tests.Users;

public class AdministratorFlagTests
{
    private const string NoUnlockedAdministrator = "This change would leave no unlocked administrator; make another user an administrator first.";

    private const string NoAdministrator = "This change would leave no administrator; make another user an administrator first.";

    public static TheoryData<string> TakingAwayChanges => ["clear", "lock", "remove"];

    [Fact]
    public async Task WhenAFullAdministratorSetsTheFlag_ThenItIsStoredAndShownWithoutEndingSessions()
    {
        // Arrange
        await using var graph = await AuthenticationTestGraph.CreateAsync();
        await graph.AddUserAsync("mom", [BuiltInRoles.ReaderName]);
        var momId = graph.UserStore.GetUserId("mom")!;
        var stampBefore = await graph.GetSecurityStampAsync(momId);
        var changed = new List<string>();
        graph.UserStore.UserChanged += changed.Add;

        // Act
        var result = await graph.AdministrationAs(graph.AdminUserId).SetAdministratorAsync("mom", true, CancellationToken.None);

        // Assert
        Assert.True(result.Succeeded, result.Error);
        Assert.True(graph.UserStore.IsAdministrator(momId));
        Assert.True(graph.Authorization.Users["mom"].IsAdministrator);
        Assert.True((await graph.UserManager.FindByNameAsync("mom"))!.IsAdministrator);
        Assert.Equal([BuiltInRoles.ReaderName], graph.UserStore.GetRoles(momId));
        Assert.Equal(stampBefore, await graph.GetSecurityStampAsync(momId));
        Assert.Equal([momId], changed);
    }

    [Theory]
    [InlineData(NameRules.AnonymousUserName)]
    [InlineData(NameRules.McpUserName)]
    public async Task WhenTheFlagIsSetOnMcpOrAnonymous_ThenItIsRefused(string userName)
    {
        // Arrange
        await using var graph = await AuthenticationTestGraph.CreateAsync();
        var userId = graph.UserStore.GetUserId(userName)!;

        // Act
        var result = await graph.AdministrationAs(graph.AdminUserId).SetAdministratorAsync(userName, true, CancellationToken.None);

        // Assert
        Assert.False(result.Succeeded);
        Assert.Equal($"The built-in user '{userName}' cannot be an administrator.", result.Error);
        Assert.False(graph.UserStore.IsAdministrator(userId));
        Assert.False(graph.Authorization.Users[userName].IsAdministrator);
        Assert.False((await graph.UserManager.FindByNameAsync(userName))!.IsAdministrator);
    }

    [Fact]
    public async Task WhenAStoredFlagIsOnABuiltInOrLockedUser_ThenTheStoreDoesNotCountThemAsAdministrators()
    {
        // Arrange
        await using var graph = await AuthenticationTestGraph.CreateAsync();
        await graph.AddUserAsync("boss", [BuiltInRoles.ReaderName]);
        await graph.SetAdministratorFlagAsync(NameRules.AnonymousUserName, true);
        await graph.SetAdministratorFlagAsync("boss", true);
        await graph.SetLockoutEndAsync("boss", ApplicationUser.AdministratorLockoutEnd);

        // Act
        var isAnonymousAdministrator = graph.UserStore.IsAdministrator(graph.UserStore.GetUserId(NameRules.AnonymousUserName)!);
        var isBossAdministrator = graph.UserStore.IsAdministrator(graph.UserStore.GetUserId("boss")!);
        var isUnknownAdministrator = graph.UserStore.IsAdministrator("unknown");

        // Assert
        Assert.False(isAnonymousAdministrator);
        Assert.False(isBossAdministrator);
        Assert.False(isUnknownAdministrator);
        Assert.True(graph.Authorization.Users["boss"].IsAdministrator);
        Assert.False(graph.Authorization.Users[NameRules.AnonymousUserName].IsAdministrator);
    }

    [Theory]
    [MemberData(nameof(TakingAwayChanges))]
    public async Task WhenTheLastUnlockedAdministratorClearsLocksOrRemovesThemselves_ThenItIsRefused(string change)
    {
        // Arrange: boss keeps full administration by roles, so only the flag rule refuses
        await using var graph = await AuthenticationTestGraph.CreateAsync();
        await graph.AddUserAsync("boss", [BuiltInRoles.EverythingName]);
        var administration = graph.AdministrationAs(graph.AdminUserId);

        // Act
        var result = await ApplyAsync(administration, "admin", change);

        // Assert
        Assert.False(result.Succeeded);
        Assert.Equal(NoUnlockedAdministrator, result.Error);
        Assert.True(graph.UserStore.IsAdministrator(graph.AdminUserId));
        Assert.False(graph.Authorization.Users["admin"].IsLocked);
    }

    [Theory]
    [MemberData(nameof(TakingAwayChanges))]
    public async Task WhenTheOnlyOtherAdministratorIsLocked_ThenTheyDoNotCount(string change)
    {
        // Arrange: dad keeps full administration by roles, so only the flag rule refuses
        await using var graph = await AuthenticationTestGraph.CreateAsync();
        await graph.AddUserAsync("boss", [BuiltInRoles.EverythingName]);
        await graph.AddUserAsync("dad", [BuiltInRoles.EverythingName]);
        var administration = graph.AdministrationAs(graph.AdminUserId);
        await AssertSucceededAsync(administration.SetAdministratorAsync("boss", true, CancellationToken.None));
        await AssertSucceededAsync(administration.SetLockedAsync("boss", true, CancellationToken.None));

        // Act
        var result = await ApplyAsync(administration, "admin", change);

        // Assert
        Assert.Equal(NoUnlockedAdministrator, result.Error);
    }

    [Theory]
    [InlineData("clear")]
    [InlineData("remove")]
    public async Task WhenOnlyALockedAdministratorIsLeft_ThenClearingOrRemovingThemIsRefused(string change)
    {
        // Arrange
        await using var graph = await AuthenticationTestGraph.CreateAsync();
        await graph.AddUserAsync("boss", [BuiltInRoles.EverythingName]);
        await graph.SetLockoutEndAsync("admin", ApplicationUser.AdministratorLockoutEnd);
        var administration = graph.AdministrationAs(graph.UserStore.GetUserId("boss"));

        // Act
        var result = await ApplyAsync(administration, "admin", change);

        // Assert
        Assert.Equal(NoAdministrator, result.Error);
        Assert.NotNull(graph.UserStore.GetUserId("admin"));
        Assert.True(graph.Authorization.Users["admin"].IsAdministrator);
    }

    [Fact]
    public async Task WhenAnotherLockedAdministratorIsLeft_ThenALockedOneCanBeCleared()
    {
        // Arrange
        await using var graph = await AuthenticationTestGraph.CreateAsync();
        await graph.AddUserAsync("boss", [BuiltInRoles.EverythingName]);
        await graph.AddUserAsync("dad", [BuiltInRoles.ReaderName]);
        await graph.SetAdministratorFlagAsync("dad", true);
        await graph.SetLockoutEndAsync("dad", ApplicationUser.AdministratorLockoutEnd);
        await graph.SetLockoutEndAsync("admin", ApplicationUser.AdministratorLockoutEnd);
        var administration = graph.AdministrationAs(graph.UserStore.GetUserId("boss"));

        // Act
        var result = await administration.SetAdministratorAsync("dad", false, CancellationToken.None);

        // Assert
        Assert.True(result.Succeeded, result.Error);
        Assert.False(graph.Authorization.Users["dad"].IsAdministrator);
    }

    [Fact]
    public async Task WhenAnotherAdministratorExists_ThenClearingTheFlagSucceeds()
    {
        // Arrange
        await using var graph = await AuthenticationTestGraph.CreateAsync();
        await graph.AddUserAsync("boss", [BuiltInRoles.ReaderName]);
        var administration = graph.AdministrationAs(graph.AdminUserId);
        await AssertSucceededAsync(administration.SetAdministratorAsync("boss", true, CancellationToken.None));
        var stampBefore = await graph.GetSecurityStampAsync(graph.AdminUserId);

        // Act
        var result = await administration.SetAdministratorAsync("admin", false, CancellationToken.None);

        // Assert
        Assert.True(result.Succeeded, result.Error);
        Assert.False(graph.UserStore.IsAdministrator(graph.AdminUserId));
        Assert.False(graph.Authorization.Users["admin"].IsAdministrator);
        Assert.False((await graph.UserManager.FindByNameAsync("admin"))!.IsAdministrator);
        Assert.True(graph.UserStore.IsAdministrator(graph.UserStore.GetUserId("boss")!));
        Assert.Equal(stampBefore, await graph.GetSecurityStampAsync(graph.AdminUserId));
    }

    [Fact]
    public async Task WhenAPersonWhoIsNotAFullAdministratorSetsTheFlag_ThenItIsRefused()
    {
        // Arrange
        await using var graph = await AuthenticationTestGraph.CreateAsync();
        await graph.RoleStore.SaveRoleAsync(null, null, UserStoreTests.PathUserManagerRole(), null, CancellationToken.None);
        await graph.AddUserAsync("manager", ["usermanager"]);
        await graph.AddUserAsync("kid", [BuiltInRoles.ReaderName]);
        var administration = graph.AdministrationAs(graph.UserStore.GetUserId("manager"));

        // Act
        var kid = await administration.SetAdministratorAsync("kid", true, CancellationToken.None);
        var own = await administration.SetAdministratorAsync("manager", true, CancellationToken.None);

        // Assert
        Assert.Equal("Only a full administrator can change whether a user is an administrator.", kid.Error);
        Assert.Equal("Only a full administrator can change whether a user is an administrator.", own.Error);
        Assert.False(graph.Authorization.Users["kid"].IsAdministrator);
        Assert.False(graph.Authorization.Users["manager"].IsAdministrator);
    }

    private static Task<UserChangeResult> ApplyAsync(IUserAdministration administration, string userName, string change) => change switch
    {
        "clear" => administration.SetAdministratorAsync(userName, false, CancellationToken.None),
        "lock" => administration.SetLockedAsync(userName, true, CancellationToken.None),
        _ => administration.RemoveAsync(userName, CancellationToken.None)
    };

    private static async Task AssertSucceededAsync(Task<UserChangeResult> change)
    {
        var result = await change;
        Assert.True(result.Succeeded, result.Error);
    }
}
