using HomeBlaze.Authentication.Blazor.Permissions;
using HomeBlaze.Authentication.Blazor.Sessions;
using HomeBlaze.Authentication.Blazor.Tests.Permissions.TestGraph;
using HomeBlaze.Authorization;
using HomeBlaze.Authorization.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Testing;
using Xunit;

namespace HomeBlaze.Authentication.Blazor.Tests.Permissions;

/// <summary>
/// A signed-in person with the administrator setting is a full administrator as the store holds the setting now, under the
/// same gates as their roles.
/// </summary>
public class AdministratorPermissionsTests
{
    [Fact]
    public async Task WhenAPersonHasTheFlag_ThenIsFullAdministratorIsTrue()
    {
        // Arrange
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: []);
        var changed = WaitForChange(graph.Permissions);

        // Act
        await graph.SetAdministratorAsync(PermissionsTestGraph.TestUserName, true);

        // Assert
        await changed.WaitAsync(TestTimeouts.Default);
        Assert.True(graph.Permissions.IsFullAdministrator);
        Assert.True(graph.Permissions.CanRead(GetDeviceMember(graph, "Temperature")));
        Assert.True(graph.Permissions.CanWrite(GetDeviceMember(graph, nameof(PermissionsTestDevice.Host))));
        Assert.True(graph.Permissions.CanInvoke(graph.Storage.TryGetRegisteredSubject()!.TryGetProperty("Create")!));
    }

    [Fact]
    public async Task WhenAPersonHoldsOnlyOperator_ThenIsFullAdministratorIsFalse()
    {
        // Arrange
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: [BuiltInRoles.OperatorName]);

        // Act
        var isFullAdministrator = graph.Permissions.IsFullAdministrator;

        // Assert
        Assert.False(isFullAdministrator);
        Assert.False(graph.Permissions.CanWrite(GetDeviceMember(graph, nameof(PermissionsTestDevice.Host))));
    }

    [Fact]
    public async Task WhenAStoredFlagIsOnAnonymous_ThenItIsNotAnAdministrator()
    {
        // Arrange
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: null, anonymousRoles: [BuiltInRoles.ReaderName]);

        // Act
        await graph.StoreAdministratorFlagAsync(NameRules.AnonymousUserName, true);
        await graph.StoreAdministratorFlagAsync(NameRules.McpUserName, true);
        var inputs = UserIdentity.SignedOut.GetPolicyInputs(graph.UserStore);

        // Assert
        Assert.False(inputs.IsAdministrator);
        Assert.False(graph.Permissions.IsFullAdministrator);
        Assert.True(graph.Permissions.CanRead(GetDeviceMember(graph, "Temperature")));
        Assert.False(graph.Permissions.CanWrite(GetDeviceMember(graph, nameof(PermissionsTestDevice.Host))));
        Assert.False(graph.UserStore.IsAdministrator(graph.UserStore.GetUserId(NameRules.McpUserName)!));
    }

    [Fact]
    public async Task WhenAFlaggedUserMustChangeTheirPassword_ThenTheyGetNothing()
    {
        // Arrange
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: []);
        await graph.SetAdministratorAsync(PermissionsTestGraph.TestUserName, true);
        var temperature = GetDeviceMember(graph, "Temperature");
        await AsyncTestHelpers.WaitUntilAsync(() => graph.Permissions.IsFullAdministrator);
        var factory = graph.Services.GetRequiredService<IRequestUserPermissionsFactory>();
        var unclaimedAdmin = PermissionsTestGraph.CreatePrincipal(graph.UserStore.GetUserId(AdminSeeding.AdminUserName)!, AdminSeeding.AdminUserName);

        // Act
        await graph.SignInTestUserAsync(mustChangePassword: true);
        await AsyncTestHelpers.WaitUntilAsync(() => !graph.Permissions.IsFullAdministrator);
        await graph.SetAdministratorClaimedAsync(false);
        var adminRequest = factory.Create(unclaimedAdmin);

        // Assert
        Assert.False(graph.Permissions.CanRead(temperature));
        Assert.Same(FixedPermissions.DenyAll, factory.Create(graph.CreateTestUserPrincipal()));
        Assert.True(graph.UserStore.IsSeededAdministratorUnclaimed);
        Assert.True(graph.UserStore.IsAdministrator(graph.UserStore.GetUserId(AdminSeeding.AdminUserName)!));
        Assert.Same(FixedPermissions.DenyAll, adminRequest);
        Assert.False(adminRequest.IsFullAdministrator);
    }

    [Fact]
    public async Task WhenAFlaggedUserIsLocked_ThenTheyGetNothing()
    {
        // Arrange
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: [BuiltInRoles.ReaderName]);
        await graph.SetAdministratorAsync(PermissionsTestGraph.TestUserName, true);
        var temperature = GetDeviceMember(graph, "Temperature");
        await AsyncTestHelpers.WaitUntilAsync(() => graph.Permissions.IsFullAdministrator);
        var factory = graph.Services.GetRequiredService<IRequestUserPermissionsFactory>();

        // Act
        await graph.SetLockedAsync(PermissionsTestGraph.TestUserName, true);
        await AsyncTestHelpers.WaitUntilAsync(() => !graph.Permissions.IsFullAdministrator);
        var request = factory.Create(graph.CreateTestUserPrincipal());

        // Assert
        Assert.False(graph.Permissions.CanRead(temperature));
        Assert.False(request.IsFullAdministrator);
        Assert.False(request.CanRead(temperature));
    }

    [Fact]
    public async Task WhenAFlaggedUserIsUnknownToTheStore_ThenTheyGetNothing()
    {
        // Arrange
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: [BuiltInRoles.ReaderName]);
        await graph.SetAdministratorAsync(PermissionsTestGraph.TestUserName, true);
        var temperature = GetDeviceMember(graph, "Temperature");
        await AsyncTestHelpers.WaitUntilAsync(() => graph.Permissions.IsFullAdministrator);
        var factory = graph.Services.GetRequiredService<IRequestUserPermissionsFactory>();

        // Act
        await graph.RemoveTestUserAsync();
        await AsyncTestHelpers.WaitUntilAsync(() => !graph.Permissions.IsFullAdministrator);
        var request = factory.Create(PermissionsTestGraph.CreatePrincipal(Guid.NewGuid().ToString(), "ghost"));

        // Assert
        Assert.False(graph.Permissions.CanRead(temperature));
        Assert.Same(FixedPermissions.DenyAll, request);
    }

    [Fact]
    public async Task WhenTheFlagIsClearedWhileTheCircuitIsOpen_ThenIsFullAdministratorTurnsFalseAtOnce()
    {
        // Arrange
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: [BuiltInRoles.ReaderName]);
        await graph.SetAdministratorAsync(PermissionsTestGraph.TestUserName, true);
        await AsyncTestHelpers.WaitUntilAsync(() => graph.Permissions.IsFullAdministrator);
        var host = GetDeviceMember(graph, nameof(PermissionsTestDevice.Host));
        Assert.True(graph.Permissions.CanWrite(host));
        var changed = WaitForChange(graph.Permissions);

        // Act
        await graph.SetAdministratorAsync(PermissionsTestGraph.TestUserName, false);

        // Assert
        await changed.WaitAsync(TestTimeouts.Default);
        Assert.False(graph.Permissions.IsFullAdministrator);
        Assert.False(graph.Permissions.CanWrite(host));
        Assert.True(graph.Permissions.CanRead(GetDeviceMember(graph, "Temperature")));
    }

    [Fact]
    public async Task WhenTheSeededAdministratorIsClaimed_ThenTheyHoldNoRolesAndAreAFullAdministrator()
    {
        // Arrange
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: null);
        await graph.SetAdministratorClaimedAsync(false);
        var adminId = graph.UserStore.GetUserId(AdminSeeding.AdminUserName)!;
        var factory = graph.Services.GetRequiredService<IRequestUserPermissionsFactory>();

        // Act
        var inputs = UserIdentity.From(PermissionsTestGraph.CreatePrincipal(adminId, AdminSeeding.AdminUserName)).GetPolicyInputs(graph.UserStore);
        var permissions = PersonPermissions.Create(graph.AuthorizationService, inputs with { MustChangePassword = false });

        // Assert
        Assert.Empty(inputs.Roles);
        Assert.True(inputs.IsAdministrator);
        Assert.True(inputs.MustChangePassword);
        Assert.True(permissions.IsFullAdministrator);
        Assert.Same(FixedPermissions.DenyAll, factory.Create(PermissionsTestGraph.CreatePrincipal(adminId, AdminSeeding.AdminUserName)));
    }

    private static RegisteredSubjectProperty GetDeviceMember(PermissionsTestGraph graph, string name) =>
        graph.Device.TryGetRegisteredSubject()!.TryGetProperty(name)!;

    private static Task WaitForChange(IUserPermissions permissions)
    {
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        permissions.Changed += () => changed.TrySetResult();
        return changed.Task;
    }
}
