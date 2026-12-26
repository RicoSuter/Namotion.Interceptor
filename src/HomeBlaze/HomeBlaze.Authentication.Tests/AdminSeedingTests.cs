using HomeBlaze.Authentication.Data;
using HomeBlaze.Authentication.Internal;
using HomeBlaze.Authorization;
using HomeBlaze.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Namotion.Interceptor.Authorization;
using Xunit;

namespace HomeBlaze.Authentication.Tests;

public class AdminSeedingTests
{
    [Fact]
    public async Task WhenNoUserAndNoMarkerExist_ThenAdminIsSeededWithTheFlagAndAnEmptyPasswordAndTheMarkerIsWritten()
    {
        // Arrange
        await using var graph = await AuthenticationTestGraph.CreateEmptyAsync();

        // Act
        var outcome = await graph.SeedAsync();

        // Assert
        Assert.Equal(SeedOutcome.Seeded, outcome);
        var admin = await graph.UserManager.FindByNameAsync("admin");
        Assert.NotNull(admin);
        Assert.True(admin.AllowsEmptyPassword);
        Assert.True(admin.MustChangePassword);
        Assert.Null(admin.PasswordHash);
        Assert.True(admin.LockoutEnabled);
        Assert.True(admin.IsAdministrator);
        Assert.True(graph.UserStore.IsAdministrator(graph.AdminUserId));
        Assert.True(graph.Authorization.Users["admin"].IsAdministrator);
        Assert.False(graph.Authorization.Users[BuiltInUsers.AnonymousName].IsAdministrator);
        Assert.False(graph.Authorization.Users[BuiltInUsers.McpName].IsAdministrator);
        Assert.Empty(await graph.UserManager.GetRolesAsync(admin));
        Assert.True(File.Exists(AdminSeeding.MarkerPath(graph.DatabasePath)));
        Assert.True(graph.Database.IsAvailable);
    }

    [Fact]
    public async Task WhenTheDatabaseIsSeeded_ThenTheBuiltInRolesAndUsersExist()
    {
        // Arrange
        await using var graph = await AuthenticationTestGraph.CreateEmptyAsync();

        // Act
        await graph.SeedAsync();

        // Assert
        Assert.Equal(
            BuiltInRoles.All.Select(role => role.Name).Order(StringComparer.Ordinal),
            (await graph.GetBuiltInRoleNamesAsync()).Order(StringComparer.Ordinal));

        var anonymous = await graph.UserManager.FindByNameAsync(BuiltInUsers.AnonymousName);
        var mcp = await graph.UserManager.FindByNameAsync(BuiltInUsers.McpName);
        Assert.NotNull(anonymous);
        Assert.NotNull(mcp);
        foreach (var user in new[] { anonymous, mcp })
        {
            Assert.True(user.IsBuiltIn);
            Assert.False(user.LockoutEnabled);
            Assert.Null(user.PasswordHash);
            Assert.False(user.AllowsEmptyPassword);
        }

        Assert.Empty(await graph.UserManager.GetRolesAsync(anonymous));
        Assert.Equal([BuiltInRoles.ReaderName], await graph.UserManager.GetRolesAsync(mcp));
    }

    [Fact]
    public async Task WhenAPersonAlreadyExists_ThenNothingIsSeededAndBuiltInUsersAreKept()
    {
        // Arrange
        await using var graph = await AuthenticationTestGraph.CreateAsync();
        var mcpRolesChanged = await graph.AdministrationAs(graph.AdminUserId).SetRolesAsync(BuiltInUsers.McpName, [], CancellationToken.None);
        var adminId = graph.AdminUserId;
        File.Delete(AdminSeeding.MarkerPath(graph.DatabasePath));

        // Act
        var outcome = await graph.SeedAsync();

        // Assert
        Assert.True(mcpRolesChanged.Succeeded, mcpRolesChanged.Error);
        Assert.Equal(SeedOutcome.AlreadyHasUsers, outcome);
        Assert.Equal(adminId, graph.AdminUserId);
        Assert.Empty(graph.UserStore.McpRoles);
        Assert.True(File.Exists(AdminSeeding.MarkerPath(graph.DatabasePath)));
        Assert.True(graph.Database.IsAvailable);
    }

    [Fact]
    public async Task WhenTheMarkerExistsButNoUserDoes_ThenNothingIsSeededAndTheDatabaseIsUnavailable()
    {
        // Arrange
        await using var graph = await AuthenticationTestGraph.CreateEmptyAsync();
        await File.WriteAllTextAsync(AdminSeeding.MarkerPath(graph.DatabasePath), "seeded");

        // Act
        var outcome = await graph.SeedAsync();

        // Assert
        Assert.Equal(SeedOutcome.MarkerWithoutUsers, outcome);
        Assert.Null(await graph.UserManager.FindByNameAsync("admin"));
        Assert.False(graph.Database.IsAvailable);
        Assert.Equal(
            "The authentication database has no users although it was set up before. Run HomeBlaze once with --reset-admin.",
            graph.Database.UnavailableReason);
    }

    [Fact]
    public async Task WhenTheMarkerCannotBeWritten_ThenSeedingFailsRollsBackAndTheDatabaseIsUnavailable()
    {
        // Arrange
        await using var graph = await AuthenticationTestGraph.CreateEmptyAsync();
        var markerPath = AdminSeeding.MarkerPath(graph.DatabasePath);
        Directory.CreateDirectory(markerPath);
        try
        {
            // Act & Assert
            await Assert.ThrowsAnyAsync<Exception>(graph.SeedAsync);
            Assert.Null(await graph.UserManager.FindByNameAsync("admin"));
            Assert.Null(await graph.UserManager.FindByNameAsync(BuiltInUsers.McpName));
            Assert.False(graph.Database.IsAvailable);
            Assert.Equal(AdminSeeding.SeedingFailedReason, graph.Database.UnavailableReason);
        }
        finally
        {
            Directory.Delete(markerPath);
        }
    }

    [Fact]
    public async Task WhenTheEmptyPasswordIsReplaced_ThenAdminHasAPasswordAndNeedNotChangeIt()
    {
        // Arrange
        await using var graph = await AuthenticationTestGraph.CreateAsync(claimsAdministrator: false);

        // Act
        await graph.ReplaceEmptyPasswordAsync();

        // Assert
        var admin = (await graph.UserManager.FindByNameAsync("admin"))!;
        Assert.NotNull(admin.PasswordHash);
        Assert.False(admin.AllowsEmptyPassword);
        Assert.False(admin.MustChangePassword);
        Assert.True(graph.Database.IsAvailable);
    }

    [Fact]
    public async Task WhenTheEmptyPasswordCannotBeReplaced_ThenItThrowsAndTheDatabaseIsUnavailable()
    {
        // Arrange
        await using var graph = await AuthenticationTestGraph.CreateAsync(claimsAdministrator: false);
        graph.FailUserUpdatesWhen = user => user.UserName == "admin";

        // Act & Assert
        await Assert.ThrowsAnyAsync<Exception>(graph.ReplaceEmptyPasswordAsync);
        Assert.False(graph.Database.IsAvailable);
        Assert.Equal(AdminSeeding.SeedingFailedReason, graph.Database.UnavailableReason);
        Assert.Null((await graph.UserManager.FindByNameAsync("admin"))!.PasswordHash);
    }

    [Fact]
    public async Task WhenTheDatabaseIsUnavailable_ThenNothingIsSeeded()
    {
        // Arrange
        await using var graph = await AuthenticationTestGraph.CreateEmptyAsync();
        graph.Database.MarkUnavailable("Something else went wrong.");

        // Act
        var outcome = await graph.SeedAsync();

        // Assert
        Assert.Equal(SeedOutcome.DatabaseUnavailable, outcome);
        Assert.Null(await graph.UserManager.FindByNameAsync("admin"));
        Assert.False(File.Exists(AdminSeeding.MarkerPath(graph.DatabasePath)));
        Assert.Equal("Something else went wrong.", graph.Database.UnavailableReason);
    }

    [Fact]
    public async Task WhenAdminWithLockoutDisabledIsReset_ThenItSucceedsAndLockoutIsEnabled()
    {
        // Arrange
        await using var graph = await AuthenticationTestGraph.CreateAsync();
        var userManager = graph.UserManager;
        var admin = (await userManager.FindByNameAsync("admin"))!;
        Assert.True((await userManager.SetLockoutEnabledAsync(admin, false)).Succeeded);

        // Act
        await graph.ResetAdminAsync();

        // Assert
        var reset = (await graph.UserManager.FindByNameAsync("admin"))!;
        Assert.True(reset.LockoutEnabled);
        Assert.Null(reset.LockoutEnd);
        Assert.True(reset.AllowsEmptyPassword);
    }

    [Fact]
    public async Task WhenAdminIsReset_ThenEverySecurityStampChangesAndAdminAllowsAnEmptyPasswordAgain()
    {
        // Arrange
        await using var graph = await AuthenticationTestGraph.CreateAsync();
        var momStamp = await graph.GetSecurityStampAsync((await graph.CreateUserAsync("mom")).Id);

        // Act
        await graph.ResetAdminAsync();

        // Assert
        var admin = (await graph.UserManager.FindByNameAsync("admin"))!;
        Assert.True(admin.AllowsEmptyPassword);
        Assert.Null(admin.PasswordHash);
        Assert.False(await graph.UserManager.IsLockedOutAsync(admin));
        Assert.NotEqual(momStamp, await graph.GetSecurityStampAsync(graph.UserStore.GetUserId("mom")!));
    }

    [Fact]
    public async Task WhenAnAdminWithAPasswordLockedOutWithoutTheFlagIsReset_ThenItCanSignInWithAnEmptyPasswordAsAnAdministrator()
    {
        // Arrange
        await using var graph = await AuthenticationTestGraph.CreateAsync();
        await graph.AddAdministratorAsync("boss", [BuiltInRoles.ReaderName]);
        await graph.SetPasswordAsync("admin", "Secret-Password-1");
        var bossId = graph.UserStore.GetUserId("boss")!;
        var demoted = await graph.AdministrationAs(bossId).SetAdministratorAsync("admin", false, CancellationToken.None);
        var given = await graph.AdministrationAs(bossId).SetRolesAsync("admin", [BuiltInRoles.ReaderName], CancellationToken.None);
        var locked = await graph.AdministrationAs(bossId).SetLockedAsync("admin", true, CancellationToken.None);

        // Act
        await graph.ResetAdminAsync();

        // Assert
        Assert.True(demoted.Succeeded, demoted.Error);
        Assert.True(given.Succeeded, given.Error);
        Assert.True(locked.Succeeded, locked.Error);
        var admin = (await graph.UserManager.FindByNameAsync("admin"))!;
        Assert.Null(admin.PasswordHash);
        Assert.True(admin.AllowsEmptyPassword);
        Assert.True(admin.MustChangePassword);
        Assert.False(await graph.UserManager.IsLockedOutAsync(admin));
        Assert.Empty(graph.UserStore.GetRoles(admin.Id));
        Assert.True(graph.UserStore.IsAdministrator(admin.Id));
        Assert.False(graph.Authorization.Users["admin"].IsLocked);
    }

    [Theory]
    [InlineData("role that denies execute")]
    [InlineData("role that hides the authorization")]
    [InlineData("role that does not compile")]
    public async Task WhenResetAdminRuns_ThenAdminHasTheFlagAndNoOtherRoles(string lockout)
    {
        // Arrange: boss gives admin a role that keeps it from managing users: one that denies execute, also to an administrator,
        // one hiding the branch of the Authorization subject, as one hiding the folder of its file does, or one that does not
        // compile. In the last two cases boss takes the flag from admin as well.
        await using var graph = await AuthenticationTestGraph.CreateAsync();
        await graph.AddAdministratorAsync("boss", [BuiltInRoles.ReaderName]);
        var bossId = graph.UserStore.GetUserId("boss")!;
        var boss = graph.AdministrationAs(bossId);
        if (lockout != "role that denies execute")
        {
            Assert.True((await boss.SetAdministratorAsync("admin", false, CancellationToken.None)).Succeeded);
        }

        if (lockout != "role that does not compile")
        {
            var saved = await graph.RoleStore.SaveRoleAsync(null, null, new AuthorizationRole
            {
                Name = "lockout",
                Deny =
                [
                    lockout == "role that denies execute"
                        ? new PermissionRule { Actions = [AuthorizationActions.Execute] }
                        : new PermissionRule { Paths = ["Authorization/**"], Actions = AuthorizationActions.All }
                ]
            }, null, CancellationToken.None);
            Assert.True(saved.Succeeded, saved.Error);
            var assigned = await boss.SetRolesAsync("admin", ["lockout", BuiltInRoles.ReaderName], CancellationToken.None);
            Assert.True(assigned.Succeeded, assigned.Error);
        }
        else
        {
            await graph.AssignRoleThatDoesNotCompileAsync("admin", "broken");
        }

        var refusedBeforeReset = await graph.AdministrationAs(graph.AdminUserId).SetRolesAsync("boss", [BuiltInRoles.OperatorName], CancellationToken.None);

        // Act: admin signs in with the empty password and chooses one, before which they may do nothing
        await graph.ResetAdminAsync();
        var refusedUntilClaimed = await graph.AdministrationAs(graph.AdminUserId).SetRolesAsync("boss", [BuiltInRoles.OperatorName], CancellationToken.None);
        await graph.SetPasswordAsync(AdminSeeding.AdminUserName, AuthenticationTestGraph.AdminPassword);
        var administered = await graph.AdministrationAs(graph.AdminUserId).SetRolesAsync("boss", [BuiltInRoles.OperatorName], CancellationToken.None);

        // Assert
        Assert.False(refusedBeforeReset.Succeeded);
        Assert.Equal(UserStore.ActorRefusal, refusedUntilClaimed.Error);
        Assert.True((await graph.UserManager.FindByNameAsync("admin"))!.IsAdministrator);
        Assert.True(graph.UserStore.IsAdministrator(graph.AdminUserId));
        Assert.True(graph.Authorization.Users["admin"].IsAdministrator);
        Assert.Empty(graph.UserStore.GetRoles(graph.AdminUserId));
        Assert.True(administered.Succeeded, administered.Error);
    }

    [Fact]
    public async Task WhenAdminWithAnInitialPasswordIsReset_ThenTheInitialPasswordNoLongerSignsInAndItsExpiryIsCleared()
    {
        // Arrange
        await using var graph = await AuthenticationTestGraph.CreateAsync();
        await graph.AddAdministratorAsync("boss");
        var reset = await graph.AdministrationAs(graph.UserStore.GetUserId("boss")).ResetPasswordAsync("admin", CancellationToken.None);

        // Act
        await graph.ResetAdminAsync();

        // Assert
        Assert.True(reset.Succeeded, reset.Error);
        var userManager = graph.UserManager;
        var admin = (await userManager.FindByNameAsync("admin"))!;
        Assert.False(await userManager.CheckPasswordAsync(admin, reset.InitialPassword!));
        Assert.Null(admin.InitialPasswordExpiry);
    }

    [Fact]
    public async Task WhenAdminIsMissingAndIsReset_ThenItIsCreatedAndTheMarkerIsWritten()
    {
        // Arrange
        await using var graph = await AuthenticationTestGraph.CreateEmptyAsync();
        await File.WriteAllTextAsync(AdminSeeding.MarkerPath(graph.DatabasePath), "seeded");

        // Act
        await graph.ResetAdminAsync();
        var outcome = await graph.SeedAsync();

        // Assert
        var admin = await graph.UserManager.FindByNameAsync("admin");
        Assert.NotNull(admin);
        Assert.True(admin.AllowsEmptyPassword);
        Assert.True(admin.IsAdministrator);
        Assert.Empty(await graph.UserManager.GetRolesAsync(admin));
        Assert.Equal(SeedOutcome.AlreadyHasUsers, outcome);
        Assert.True(File.Exists(AdminSeeding.MarkerPath(graph.DatabasePath)));
    }

    [Fact]
    public async Task WhenTheAdminIsResetThroughTheServices_ThenTheDatabaseIsCreatedAndTheAdminSignsInWithAnEmptyPassword()
    {
        // Arrange
        using var database = new TestDatabase();
        await using var services = CreateAuthenticationServices(database.Path);

        // Act
        var isReset = await services.ResetAdminAsync();

        // Assert
        Assert.True(isReset);
        await using var scope = services.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var admin = await userManager.FindByNameAsync(AdminSeeding.AdminUserName);
        Assert.NotNull(admin);
        Assert.True(admin.AllowsEmptyPassword);
        Assert.True(admin.MustChangePassword);
        Assert.Null(admin.PasswordHash);
        Assert.True(admin.IsAdministrator);
        Assert.Empty(await userManager.GetRolesAsync(admin));
        Assert.True(File.Exists(AdminSeeding.MarkerPath(database.Path)));
    }

    [Fact]
    public async Task WhenTheAdminIsResetThroughTheServicesAndTheDatabaseCannotBeOpened_ThenItReportsFailure()
    {
        // Arrange
        // A file in place of the folder of the database makes it impossible to create.
        var blockingFile = Path.GetTempFileName();
        try
        {
            await using var services = CreateAuthenticationServices(Path.Combine(blockingFile, "authentication.db"));

            // Act
            var isReset = await services.ResetAdminAsync();

            // Assert
            Assert.False(isReset);
        }
        finally
        {
            File.Delete(blockingFile);
        }
    }

    private static ServiceProvider CreateAuthenticationServices(string databasePath)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [$"{AuthenticationOptions.SectionName}:{nameof(AuthenticationOptions.Database)}"] = databasePath })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHomeBlazeServices();
        services.AddHomeBlazeAuthorization();
        services.AddHomeBlazeAuthentication(configuration);
        return services.BuildServiceProvider();
    }

    [Fact]
    public void WhenTheResetSwitchIsFollowedBySettings_ThenTheSettingsReachTheConfiguration()
    {
        // Arrange
        string[] args = ["--Reset-Admin", "--Authentication:Database", "/data/auth.db"];

        // Act
        var remaining = AuthenticationServiceProviderExtensions.RemoveResetAdminSwitch(args, out var isResetRequested);
        var configuration = new ConfigurationBuilder().AddCommandLine(remaining).Build();

        // Assert
        Assert.True(isResetRequested);
        Assert.Equal("/data/auth.db", configuration["Authentication:Database"]);
    }

    [Fact]
    public void WhenTheResetSwitchIsNotGiven_ThenTheArgumentsStayAsTheyAre()
    {
        // Act
        var remaining = AuthenticationServiceProviderExtensions.RemoveResetAdminSwitch(["--urls", "http://+:80"], out var isResetRequested);

        // Assert
        Assert.False(isResetRequested);
        Assert.Equal(["--urls", "http://+:80"], remaining);
    }
}
