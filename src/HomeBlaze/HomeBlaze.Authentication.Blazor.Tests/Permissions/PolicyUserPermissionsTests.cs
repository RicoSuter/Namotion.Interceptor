using System.Collections.Immutable;
using System.Security.Claims;
using System.Text.Json;
using HomeBlaze.Abstractions;
using HomeBlaze.Authentication.Blazor.Permissions;
using HomeBlaze.Authentication.Blazor.Sessions;
using HomeBlaze.Authentication.Blazor.Tests.Permissions.TestGraph;
using HomeBlaze.Authorization;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Services;
using HomeBlaze.Storage;
using HomeBlaze.Storage.Abstractions.Metadata;
using HomeBlaze.Storage.Files;
using HomeBlaze.Storage.Internal;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Testing;
using Xunit;

namespace HomeBlaze.Authentication.Blazor.Tests.Permissions;

public class PolicyUserPermissionsTests
{
    private static readonly AuthorizationRole UserManagerRole = new()
    {
        Name = "usermanager",
        Allow =
        [
            new PermissionRule { Paths = ["Authorization/**"], Actions = [AuthorizationActions.Administer] },
            new PermissionRule { Paths = ["Storage/**"], Actions = [AuthorizationActions.Administer] }
        ]
    };

    // Reads everything and administers the user "kid" only.
    private static readonly AuthorizationRole KidManagerRole = new()
    {
        Name = "kidmanager",
        Includes = [BuiltInRoles.ReaderName],
        Allow = [new PermissionRule { Paths = ["Authorization/Users[kid]/*"], Actions = [AuthorizationActions.Administer] }]
    };

    [Fact]
    public async Task WhenTheUserHoldsReader_ThenTheyReadButDoNotWriteState()
    {
        // Arrange
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: [BuiltInRoles.ReaderName]);
        var temperature = graph.Device.TryGetRegisteredSubject()!.TryGetProperty("Temperature")!;

        // Act & Assert
        Assert.True(graph.Permissions.CanRead(temperature));
        Assert.False(graph.Permissions.CanWrite(temperature));
    }

    [Theory]
    [InlineData(BuiltInRoles.OperatorName, false)]
    [InlineData(BuiltInRoles.AgentName, true)]
    [InlineData(BuiltInRoles.EverythingName, true)]
    public async Task WhenAPersonIsAskedWhetherTheyMayEditAPage_ThenTheActionEditDecides(string roleName, bool expected)
    {
        // Arrange
        await using var graph = await PermissionsTestGraph.CreateAsync([roleName]);
        var content = AddPage(graph).TryGetRegisteredSubject()!.TryGetProperty(nameof(MarkdownFile.Content))!;

        // Act
        var canEdit = graph.Permissions.CanEdit(content);

        // Assert
        Assert.Equal(expected, canEdit);
    }

    [Fact]
    public async Task WhenAMemberIsConfiguration_ThenOnlyAFullAdministratorMayWriteIt()
    {
        // Arrange: administer on everything without the role everything makes no full administrator, only one of users
        var userAdministratorRole = new AuthorizationRole
        {
            Name = "useradministrator",
            Includes = [BuiltInRoles.ReaderName],
            Allow = [new PermissionRule { Paths = ["**"], Actions = [AuthorizationActions.Administer] }]
        };
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: null, customRoles: [userAdministratorRole]);
        var host = graph.Device.TryGetRegisteredSubject()!.TryGetProperty(nameof(PermissionsTestDevice.Host))!;
        var administrator = PrincipalPermissions.Create(graph.AuthorizationService, [], PrincipalKind.Person, isAdministrator: true);
        var theOperator = PrincipalPermissions.Create(graph.AuthorizationService, [BuiltInRoles.OperatorName], PrincipalKind.Person, isAdministrator: false);
        var userAdministrator = PrincipalPermissions.Create(graph.AuthorizationService, [userAdministratorRole.Name], PrincipalKind.Person, isAdministrator: false);

        // Act & Assert
        Assert.True(administrator.CanWrite(host));
        Assert.False(theOperator.CanWrite(host));
        Assert.True(userAdministrator.Principal.Policy.IsAllowed(host, AuthorizationActions.Administer));
        Assert.False(userAdministrator.CanWrite(host));
    }

    [Fact]
    public async Task WhenAConfigurationMemberIsRoleScoped_ThenAFullAdministratorOutsideTheScopeCannotWriteIt()
    {
        // Arrange: kid has deny rules that the scope roles lack, so the full administrator holding it may not act through them
        var kidRole = new AuthorizationRole
        {
            Name = "kid",
            Deny = [new PermissionRule { Paths = ["Heating/**"], Actions = [PermissionAction.Write] }]
        };
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: null, customRoles: [kidRole]);
        var scoped = new PermissionsTestScopedDevice { ScopedMemberName = nameof(PermissionsTestScopedDevice.Host), ScopeRoles = [BuiltInRoles.OperatorName] };
        graph.Root.Children = new Dictionary<string, IInterceptorSubject>(graph.Root.Children) { ["Scoped"] = scoped };
        var host = scoped.TryGetRegisteredSubject()!.TryGetProperty(nameof(PermissionsTestScopedDevice.Host))!;
        var outsideAdministrator = PrincipalPermissions.Create(graph.AuthorizationService, [kidRole.Name], PrincipalKind.Person, isAdministrator: true);
        var administrator = PrincipalPermissions.Create(graph.AuthorizationService, [], PrincipalKind.Person, isAdministrator: true);
        Assert.True(outsideAdministrator.Principal.IsFullAdministrator);
        Assert.True(outsideAdministrator.CanAdminister(host));

        // Act
        var outsideAdministratorCanWrite = outsideAdministrator.CanWrite(host);
        var administratorCanWrite = administrator.CanWrite(host);

        // Assert
        Assert.False(outsideAdministratorCanWrite);
        Assert.True(administratorCanWrite);
    }

    [Fact]
    public async Task WhenASubjectIsNotVisible_ThenItsMembersAreNeitherReadNorWrittenNorInvokedNorEdited()
    {
        // Arrange: no member of the device is readable, so it is not visible, while operator allows writing and running
        // and the role allows editing
        var hidden = new AuthorizationRole
        {
            Name = "no-device",
            Includes = [BuiltInRoles.OperatorName],
            Allow = [new PermissionRule { Types = [typeof(PermissionsTestDevice).FullName!], Actions = [AuthorizationActions.Edit] }],
            Deny = [new PermissionRule { Types = [typeof(PermissionsTestDevice).FullName!], Actions = [PermissionAction.Read] }]
        };
        await using var graph = await PermissionsTestGraph.CreateAsync(["no-device"], [hidden]);
        var device = graph.Device.TryGetRegisteredSubject()!;
        var temperature = device.TryGetProperty(nameof(PermissionsTestDevice.Temperature))!;
        var reset = device.TryGetProperty("Reset")!;
        var policy = graph.AuthorizationService.GetPolicy(["no-device"], PrincipalKind.Person).Policy;
        Assert.True(policy.CanWrite(temperature));
        Assert.True(policy.IsAllowed(reset, AuthorizationActions.Execute));
        Assert.True(policy.IsAllowed(temperature, AuthorizationActions.Edit));

        // Act & Assert
        Assert.False(graph.Permissions.IsVisible(device));
        Assert.False(graph.Permissions.CanRead(temperature));
        Assert.False(graph.Permissions.CanWrite(temperature));
        Assert.False(graph.Permissions.CanWriteMetadata(device, null));
        Assert.False(graph.Permissions.CanInvoke(reset));
        Assert.False(graph.Permissions.CanEdit(temperature));
        Assert.False(graph.Permissions.CanReadHistory(temperature));
    }

    [Fact]
    public async Task WhenAMemberOfAVisibleSubjectMayBeWrittenButNotRead_ThenItIsWritable()
    {
        // Arrange: the device stays visible through its other members
        var writeOnly = new AuthorizationRole
        {
            Name = "write-only-temperature",
            Includes = [BuiltInRoles.OperatorName],
            Deny = [new PermissionRule { Paths = ["**/" + nameof(PermissionsTestDevice.Temperature)], Actions = [PermissionAction.Read] }]
        };
        await using var graph = await PermissionsTestGraph.CreateAsync(["write-only-temperature"], [writeOnly]);
        var device = graph.Device.TryGetRegisteredSubject()!;
        var temperature = device.TryGetProperty(nameof(PermissionsTestDevice.Temperature))!;

        // Act & Assert
        Assert.True(graph.Permissions.IsVisible(device));
        Assert.False(graph.Permissions.CanRead(temperature));
        Assert.True(graph.Permissions.CanWrite(temperature));
    }

    [Fact]
    public async Task WhenThePersonMustChangeTheirPassword_ThenTheyMayNeitherSeeNorDoAnythingUntilTheyChangeIt()
    {
        // Arrange
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: [BuiltInRoles.EverythingName]);
        var temperature = graph.Device.TryGetRegisteredSubject()!.TryGetProperty("Temperature")!;
        var administration = PermissionServiceCollectionExtensions.CreateUserAdministration(graph.UserStore, graph.CurrentUser);
        Assert.True(graph.Permissions.CanRead(temperature));

        // Act
        await graph.SignInTestUserAsync(mustChangePassword: true);
        await AsyncTestHelpers.WaitUntilAsync(() => !graph.Permissions.CanRead(temperature));
        var added = await administration.AddUserAsync("kid", null, [BuiltInRoles.ReaderName], CancellationToken.None);

        // Assert
        Assert.False(graph.Permissions.CanWrite(temperature));
        Assert.False(graph.Permissions.IsVisible(graph.Device.TryGetRegisteredSubject()!));
        Assert.Equal([BuiltInRoles.ReaderName], graph.Permissions.GetActThrough([BuiltInRoles.ReaderName]).MissingRoles);
        Assert.False(added.Succeeded);
        Assert.Null(graph.UserStore.GetUserId("kid"));
    }

    [Fact]
    public async Task WhenThePersonMustChangeTheirPasswordOrIsSignedOut_ThenTheRoleAdministrationRefusesTheirChanges()
    {
        // Arrange
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: [BuiltInRoles.EverythingName]);
        var roleAdministration = PermissionServiceCollectionExtensions.CreateRoleAdministration(graph.RoleStore, graph.UserStore, graph.CurrentUser);
        var allowed = await roleAdministration.SaveRoleAsync(null, new AuthorizationRole { Name = "family", Includes = [BuiltInRoles.ReaderName] }, null, CancellationToken.None);

        // Act
        await graph.SignInTestUserAsync(mustChangePassword: true);
        await AsyncTestHelpers.WaitUntilAsync(() => graph.CurrentUser.GetPolicyInputs().MustChangePassword);
        var savedWhileMustChange = await roleAdministration.SaveRoleAsync(null, new AuthorizationRole { Name = "guests", Includes = [BuiltInRoles.ReaderName] }, null, CancellationToken.None);
        var deletedWhileMustChange = await roleAdministration.DeleteRoleAsync("family", roleAdministration.GetConcurrencyStamp("family"), CancellationToken.None);
        graph.SignOut();
        await AsyncTestHelpers.WaitUntilAsync(() => graph.CurrentUser.UserId is null);
        var renamedWhileSignedOut = await roleAdministration.RenameRoleAsync("family", "household", CancellationToken.None);

        // Assert
        Assert.True(allowed.Succeeded, allowed.Error);
        Assert.False(savedWhileMustChange.Succeeded);
        Assert.False(deletedWhileMustChange.Succeeded);
        Assert.False(renamedWhileSignedOut.Succeeded);
        Assert.NotNull(roleAdministration.GetConcurrencyStamp("family"));
        Assert.Null(roleAdministration.GetConcurrencyStamp("guests"));
        Assert.Null(roleAdministration.GetConcurrencyStamp("household"));
    }

    [Fact]
    public async Task WhenTheUserHoldsARoleThatIncludesAnother_ThenTheyHoldBothButNotTheOneAbove()
    {
        // Arrange
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: [BuiltInRoles.OperatorName]);

        // Act & Assert
        Assert.Empty(graph.Permissions.GetActThrough([BuiltInRoles.OperatorName, BuiltInRoles.ReaderName.ToLowerInvariant()]).MissingRoles);
        Assert.Equal(["somecustomrole"], graph.Permissions.GetActThrough([BuiltInRoles.ReaderName, "somecustomrole"]).MissingRoles);
        Assert.Equal([BuiltInRoles.EverythingName], graph.Permissions.GetActThrough([BuiltInRoles.EverythingName]).MissingRoles);
    }

    [Fact]
    public async Task WhenTheUserIsAnAdministrator_ThenTheyHoldAnyRole()
    {
        // Arrange
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: [], isAdministrator: true);

        // Act
        var result = graph.Permissions.GetActThrough(["somecustomrole", "other"]);

        // Assert
        Assert.True(result.IsAllowed);
        Assert.Empty(result.MissingRoles);
    }

    [Fact]
    public async Task WhenNoUserIsSignedIn_ThenTheyHoldTheRolesOfAnonymous()
    {
        // Arrange
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: null, anonymousRoles: [BuiltInRoles.ReaderName]);

        // Act & Assert
        Assert.Empty(graph.Permissions.GetActThrough([BuiltInRoles.ReaderName]).MissingRoles);
        Assert.Equal([BuiltInRoles.OperatorName], graph.Permissions.GetActThrough([BuiltInRoles.OperatorName]).MissingRoles);
    }

    [Fact]
    public async Task WhenTheUserIsAnAdministrator_ThenTheyAdministerAnyMemberAndInvokeAnyOperationThatRequiresAdministration()
    {
        // Arrange
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: [], isAdministrator: true);
        var create = graph.Storage.TryGetRegisteredSubject()!.TryGetProperty("Create")!;
        var roles = graph.Authorization.TryGetRegisteredSubject()!.TryGetProperty("Roles")!;

        // Act & Assert
        Assert.True(graph.Permissions.CanAdminister(roles));
        Assert.True(graph.Permissions.CanAdminister(create));
        Assert.True(graph.Permissions.CanInvoke(create));
    }

    [Fact]
    public async Task WhenTheUserManagesUsersOnly_ThenTheyAdministerUsersButNotOtherAdministration()
    {
        // Arrange: reader shows the authorization and the storage, whose operations run only where they are visible
        await using var graph = await PermissionsTestGraph.CreateAsync(
            roles: [BuiltInRoles.ReaderName, UserManagerRole.Name], customRoles: [UserManagerRole]);
        var userRoles = (await graph.AddUserAsync("kid")).TryGetRegisteredSubject()!.TryGetProperty("Roles")!;
        var addUser = graph.Authorization.TryGetRegisteredSubject()!.TryGetProperty("AddUser")!;
        var create = graph.Storage.TryGetRegisteredSubject()!.TryGetProperty("Create")!;

        // Act & Assert
        Assert.False(graph.Permissions.CanAdminister(graph.Authorization.TryGetRegisteredSubject()!.TryGetProperty("Roles")!));
        Assert.True(graph.Permissions.CanAdminister(userRoles));
        Assert.True(graph.Permissions.CanInvoke(addUser));
        // The policy grants administer on the storage; only the scope of administration refuses it.
        Assert.True(graph.AuthorizationService.GetPolicy([UserManagerRole.Name], PrincipalKind.Person).Policy.IsAllowed(create, AuthorizationActions.Administer));
        Assert.False(graph.Permissions.CanInvoke(create));
        Assert.False(graph.Permissions.CanAdminister(create));
    }

    [Fact]
    public async Task WhenTheUserHoldsEverything_ThenTheySeeUsersAndReadButDoNotWriteTheirMembers()
    {
        // Arrange
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: [BuiltInRoles.EverythingName]);
        var admin = graph.Authorization.Users[AdminSeeding.AdminUserName].TryGetRegisteredSubject()!;
        var userName = admin.TryGetProperty(nameof(User.UserName))!;

        // Act & Assert
        Assert.True(graph.Permissions.IsVisible(admin));
        Assert.True(graph.Permissions.CanRead(userName));
        Assert.True(graph.Permissions.CanReadHistory(userName));
        Assert.False(graph.Permissions.CanWrite(userName));
    }

    [Fact]
    public async Task WhenAnotherUserSignsInWhileAUserOperationIsPending_ThenTheOperationStillRuns()
    {
        // Arrange
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: [], isAdministrator: true);
        var kid = await graph.AddUserAsync("kid");
        await graph.AddUserAsync("other");
        var setDisplayName = kid.TryGetRegisteredSubject()!.TryGetProperty("SetDisplayName")!;
        var administration = new UserAdministration(graph.UserStore, () => graph.UserStore.GetUserId(PermissionsTestGraph.TestUserName));

        // Act
        await graph.UserStore.RecordSignInAsync(graph.UserStore.GetUserId("other")!, CancellationToken.None);
        var canInvoke = graph.Permissions.CanInvoke(setDisplayName);
        await kid.SetDisplayNameAsync(administration, "Kid", CancellationToken.None);

        // Assert
        Assert.True(canInvoke);
        Assert.Same(kid, graph.Authorization.Users["kid"]);
        Assert.Equal("Kid", kid.DisplayName);
    }

    [Fact]
    public async Task WhenTheUserManagesOneUser_ThenTheySeeThatUserButNoOther()
    {
        // Arrange
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: [KidManagerRole.Name], customRoles: [KidManagerRole]);
        await graph.AddUserAsync("kid");
        await graph.AddUserAsync("other");
        var kid = graph.Authorization.Users["kid"].TryGetRegisteredSubject()!;
        var other = graph.Authorization.Users["other"].TryGetRegisteredSubject()!;

        // Act & Assert
        Assert.True(graph.Permissions.IsVisible(kid));
        Assert.True(graph.Permissions.CanRead(kid.TryGetProperty(nameof(User.Roles))!));
        Assert.False(graph.Permissions.CanWrite(kid.TryGetProperty(nameof(User.Roles))!));
        Assert.False(graph.Permissions.IsVisible(other));
        Assert.False(graph.Permissions.CanRead(other.TryGetProperty(nameof(User.Roles))!));
    }

    [Fact]
    public async Task WhenTheUserManagesUsersButCannotReadTheAuthorization_ThenUsersStayHidden()
    {
        // Arrange
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: [UserManagerRole.Name], customRoles: [UserManagerRole]);
        var kid = (await graph.AddUserAsync("kid")).TryGetRegisteredSubject()!;

        // Act & Assert
        Assert.False(graph.Permissions.IsVisible(kid));
        Assert.False(graph.Permissions.CanRead(kid.TryGetProperty(nameof(User.Roles))!));
    }

    [Fact]
    public async Task WhenTheUserHoldsOperator_ThenUsersStayHidden()
    {
        // Arrange
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: [BuiltInRoles.OperatorName]);
        var admin = graph.Authorization.Users[AdminSeeding.AdminUserName].TryGetRegisteredSubject()!;
        var userName = admin.TryGetProperty(nameof(User.UserName))!;

        // Act & Assert
        Assert.True(graph.Permissions.IsVisible(graph.Authorization.TryGetRegisteredSubject()!));
        Assert.False(graph.Permissions.IsVisible(admin));
        Assert.False(graph.Permissions.CanRead(userName));
        Assert.False(graph.Permissions.CanReadHistory(userName));
    }

    [Fact]
    public async Task WhenNoUserIsSignedInAndAnonymousHoldsEverything_ThenUsersStayHidden()
    {
        // Arrange
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: null, anonymousRoles: [BuiltInRoles.EverythingName]);
        var admin = graph.Authorization.Users[AdminSeeding.AdminUserName].TryGetRegisteredSubject()!;
        var userName = admin.TryGetProperty(nameof(User.UserName))!;

        // Act & Assert
        Assert.True(graph.Permissions.IsVisible(graph.Authorization.TryGetRegisteredSubject()!));
        Assert.False(graph.Permissions.IsVisible(admin));
        Assert.False(graph.Permissions.CanRead(userName));
        Assert.False(graph.Permissions.CanReadHistory(userName));
    }

    [Fact]
    public async Task WhenAnAgentHoldsEverything_ThenItNeitherSeesUsersNorReadsTheirMembers()
    {
        // Arrange
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: null);
        var admin = graph.Authorization.Users[AdminSeeding.AdminUserName].TryGetRegisteredSubject()!;
        var userName = admin.TryGetProperty(nameof(User.UserName))!;

        // Act
        var policy = graph.AuthorizationService.GetPolicy([BuiltInRoles.EverythingName]).Policy;
        var permissions = PrincipalPermissions.Create(graph.AuthorizationService, [BuiltInRoles.EverythingName], PrincipalKind.NonHuman, isAdministrator: false);

        // Assert
        Assert.False(policy.CanRead(userName));
        Assert.False(policy.IsReadable(admin));
        Assert.False(permissions.CanRead(userName));
        Assert.False(permissions.CanReadHistory(userName));
        Assert.False(permissions.IsVisible(admin));
    }

    [Fact]
    public async Task WhenANonHumanPrincipalHoldsEverything_ThenItCannotAdministerUsers()
    {
        // Arrange
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: null);
        var user = await graph.AddUserAsync("kid", [BuiltInRoles.ReaderName]);
        var permissions = PrincipalPermissions.Create(graph.AuthorizationService, [BuiltInRoles.EverythingName], PrincipalKind.NonHuman, isAdministrator: false);

        // Act
        var canAdminister = permissions.CanAdminister(user.TryGetRegisteredSubject()!.TryGetProperty(nameof(User.Roles))!);

        // Assert
        Assert.False(canAdminister);
    }

    [Fact]
    public async Task WhenNoUserIsSignedInAndAnonymousHasNoRoles_ThenNothingIsShown()
    {
        // Arrange
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: null);

        // Act & Assert
        Assert.False(graph.Permissions.IsVisible(graph.Device.TryGetRegisteredSubject()!));
    }

    [Fact]
    public async Task WhenNoUserIsSignedInAndAnonymousHoldsReader_ThenTheVisitorReadsWithTheRolesOfAnonymous()
    {
        // Arrange
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: null, anonymousRoles: [BuiltInRoles.ReaderName]);
        var temperature = graph.Device.TryGetRegisteredSubject()!.TryGetProperty("Temperature")!;

        // Act & Assert
        Assert.True(graph.Permissions.IsVisible(graph.Device.TryGetRegisteredSubject()!));
        Assert.True(graph.Permissions.CanRead(temperature));
        Assert.False(graph.Permissions.CanWrite(temperature));
        Assert.False(graph.Permissions.CanAdminister(temperature));
    }

    [Fact]
    public async Task WhenTheSignedInUserIsRemoved_ThenNothingIsAllowedEvenThoughAnonymousHoldsRoles()
    {
        // Arrange
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: [BuiltInRoles.OperatorName], anonymousRoles: [BuiltInRoles.ReaderName]);
        var temperature = graph.Device.TryGetRegisteredSubject()!.TryGetProperty("Temperature")!;
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        graph.Permissions.Changed += () => changed.TrySetResult();

        // Act
        await graph.RemoveTestUserAsync();

        // Assert
        await changed.Task.WaitAsync(TestTimeouts.Default);
        Assert.False(graph.Permissions.CanRead(temperature));
        Assert.False(graph.Permissions.IsVisible(graph.Device.TryGetRegisteredSubject()!));
    }

    [Fact]
    public async Task WhenTheUsersRolesChange_ThenChangedIsRaisedAndTheNewPolicyApplies()
    {
        // Arrange
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: [BuiltInRoles.ReaderName]);
        var temperature = graph.Device.TryGetRegisteredSubject()!.TryGetProperty("Temperature")!;
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        graph.Permissions.Changed += () => changed.TrySetResult();
        var missingBefore = graph.Permissions.GetActThrough([BuiltInRoles.OperatorName]).MissingRoles;

        // Act
        await graph.SetRolesAsync([BuiltInRoles.OperatorName]);

        // Assert
        Assert.Equal([BuiltInRoles.OperatorName], missingBefore);
        await changed.Task.WaitAsync(TestTimeouts.Default);
        Assert.Empty(graph.Permissions.GetActThrough([BuiltInRoles.OperatorName]).MissingRoles);
        Assert.True(graph.Permissions.CanWrite(temperature));
    }

    [Fact]
    public async Task WhenTheUserSignsOut_ThenChangedIsRaisedAndTheRolesOfAnonymousApply()
    {
        // Arrange
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: [BuiltInRoles.OperatorName]);
        var temperature = graph.Device.TryGetRegisteredSubject()!.TryGetProperty("Temperature")!;
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        graph.Permissions.Changed += () => changed.TrySetResult();

        // Act
        graph.SignOut();

        // Assert
        await changed.Task.WaitAsync(TestTimeouts.Default);
        Assert.False(graph.Permissions.CanRead(temperature));
    }

    [Fact]
    public async Task WhenARoleOfTheUserIsRenamed_ThenTheUserKeepsItsPolicyUnderTheNewName()
    {
        // Arrange
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: [UserManagerRole.Name], customRoles: [UserManagerRole]);
        await graph.AddUserAsync("kid");

        // Act
        var renamed = await graph.RoleStore.RenameRoleAsync(null, UserManagerRole.Name, "managers", CancellationToken.None);

        // Assert
        Assert.True(renamed.Succeeded, renamed.Error);
        Assert.Equal(["managers"], graph.CurrentUser.Roles);
        // The users are projected anew with the new role name, so the member is read after the rename.
        var userRoles = graph.Authorization.Users["kid"].TryGetRegisteredSubject()!.TryGetProperty("Roles")!;
        await AsyncTestHelpers.WaitUntilAsync(() => graph.Permissions.CanAdminister(userRoles));
    }

    [Fact]
    public async Task WhenTheUserHoldsOperator_ThenTheyInvokeAPlainOperationButNotOneThatRequiresAdministration()
    {
        // Arrange
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: [BuiltInRoles.OperatorName]);
        var storage = graph.Storage.TryGetRegisteredSubject()!;
        var refresh = storage.TryGetProperty("Refresh")!;
        var create = storage.TryGetProperty("Create")!;

        // Act & Assert
        Assert.True(graph.Permissions.CanInvoke(refresh));
        Assert.False(graph.Permissions.CanInvoke(create));
    }

    [Fact]
    public async Task WhenAChangedHandlerOfThePermissionsThrows_ThenLaterHandlersRunAndTheRoleChangeSucceeds()
    {
        // Arrange
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: [BuiltInRoles.ReaderName]);
        var temperature = graph.Device.TryGetRegisteredSubject()!.TryGetProperty("Temperature")!;
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        graph.Permissions.Changed += () => throw new InvalidOperationException("A component failed.");
        graph.Permissions.Changed += () => changed.TrySetResult();

        // Act
        await graph.SetRolesAsync([BuiltInRoles.OperatorName]);

        // Assert
        await changed.Task.WaitAsync(TestTimeouts.Default);
        Assert.True(graph.Permissions.CanWrite(temperature));
    }

    [Fact]
    public async Task WhenAChangedHandlerOfTheCurrentUserThrows_ThenPermissionsSubscribedLaterStillFollows()
    {
        // Arrange
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: [BuiltInRoles.ReaderName]);
        var temperature = graph.Device.TryGetRegisteredSubject()!.TryGetProperty("Temperature")!;
        graph.CurrentUser.Changed += () => throw new InvalidOperationException("A subscriber failed.");
        using var permissions = new PolicyUserPermissions(graph.AuthorizationService, graph.CurrentUser, NullLogger<PolicyUserPermissions>.Instance);
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        permissions.Changed += () => changed.TrySetResult();

        // Act
        await graph.SetRolesAsync([BuiltInRoles.OperatorName]);

        // Assert
        await changed.Task.WaitAsync(TestTimeouts.Default);
        Assert.True(permissions.CanWrite(temperature));
    }

    [Fact]
    public async Task WhenTheCircuitIsSignedOut_ThenItsAdministrationResolvedBeforeRefusesEveryChange()
    {
        // Arrange
        await using var host = await AuthenticationTestHost.StartAsync();
        await using var scope = host.Services.CreateAsyncScope();
        var authenticationState = await AuthenticationTestHost.SignInScopeAsync(scope.ServiceProvider, AdminSeeding.AdminUserName);
        var administration = scope.ServiceProvider.GetRequiredService<IUserAdministration>();
        var beforeSignOut = await administration.AddUserAsync("kid", null, [BuiltInRoles.ReaderName], CancellationToken.None);

        // Act
        authenticationState.SetAuthenticationState(Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity()))));
        var afterSignOut = await administration.AddUserAsync("other", null, [BuiltInRoles.ReaderName], CancellationToken.None);

        // Assert
        Assert.True(beforeSignOut.Succeeded, beforeSignOut.Error);
        Assert.False(afterSignOut.Succeeded);
        Assert.Null(host.UserStore.GetUserId("other"));
    }

    [Fact]
    public async Task WhenRevalidationSignsTheCircuitOut_ThenItsAdministrationResolvedBeforeRefusesEveryChange()
    {
        // Arrange
        await using var host = await AuthenticationTestHost.StartAsync();
        var addedBoss = await host.AdministrationAsAdmin.AddUserAsync("boss", null, [BuiltInRoles.EverythingName], CancellationToken.None);
        Assert.True(addedBoss.Succeeded, addedBoss.Error);
        await using var scope = host.Services.CreateAsyncScope();
        var authenticationState = await AuthenticationTestHost.SignInScopeAsync(scope.ServiceProvider, "boss");
        var administration = scope.ServiceProvider.GetRequiredService<IUserAdministration>();
        var signedOut = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ((AuthenticationStateProvider)authenticationState).AuthenticationStateChanged += _ => signedOut.TrySetResult();

        // Act
        var reset = await host.AdministrationAsAdmin.ResetPasswordAsync("boss", CancellationToken.None);
        await signedOut.Task.WaitAsync(TestTimeouts.Default);
        var result = await administration.AddUserAsync("kid", null, [BuiltInRoles.ReaderName], CancellationToken.None);

        // Assert
        Assert.True(reset.Succeeded, reset.Error);
        Assert.False(result.Succeeded);
        Assert.Null(host.UserStore.GetUserId("kid"));
    }

    [Fact]
    public async Task WhenTheApplicationIsComposed_ThenEachScopeGetsThePolicyOfItsSignedInPerson()
    {
        // Arrange
        await using var host = await AuthenticationTestHost.StartAsync();
        await using var scope = host.Services.CreateAsyncScope();
        var authenticationState = await AuthenticationTestHost.SignInScopeAsync(scope.ServiceProvider, AdminSeeding.AdminUserName);

        // Act
        var permissions = scope.ServiceProvider.GetRequiredService<IUserPermissions>();
        var currentUser = scope.ServiceProvider.GetRequiredService<CurrentUser>();
        var added = await scope.ServiceProvider.GetRequiredService<IUserAdministration>().AddUserAsync("kid", null, [BuiltInRoles.ReaderName], CancellationToken.None);

        // Assert
        Assert.True(added.Succeeded, added.Error);
        Assert.IsType<HomeBlazeRevalidatingAuthenticationStateProvider>(authenticationState);
        Assert.IsType<PolicyUserPermissions>(permissions);
        Assert.True(permissions.CanAdminister(host.AuthorizationSubjects.Single().TryGetRegisteredSubject()!.TryGetProperty("Roles")!));
        Assert.Equal(host.UserStore.GetUserId(AdminSeeding.AdminUserName), currentUser.UserId);
        Assert.Equal(PrincipalKind.Person, currentUser.Kind);
        Assert.Empty(currentUser.Roles);
        Assert.True(permissions.IsFullAdministrator);
    }

    [Fact]
    public async Task WhenTheOrderOfAFolderNamesAChildThePersonIsNotShown_ThenTheValueTheyAreShownLeavesItOut()
    {
        // Arrange
        var role = new AuthorizationRole
        {
            Name = "nosecret",
            Includes = [BuiltInRoles.ReaderName],
            Deny = [new PermissionRule { Paths = ["Folder/Secret/**"], Actions = [PermissionAction.Read] }]
        };
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: [role.Name], customRoles: [role]);
        var secret = new PermissionsTestDevice();
        var folder = new PermissionsTestFolder
        {
            Children = new Dictionary<string, IInterceptorSubject> { ["Docs"] = new PermissionsTestDevice(), ["Secret"] = secret }
        };
        graph.Root.Children = new Dictionary<string, IInterceptorSubject>(graph.Root.Children) { ["Folder"] = folder };
        var values = ImmutableDictionary<string, JsonElement>.Empty
            .Add("navTitle", JsonSerializer.SerializeToElement("Folder"))
            .Add(MetadataKeys.Order, JsonSerializer.SerializeToElement(new[] { "Secret", "Docs" }));
        var registeredFolder = folder.TryGetRegisteredSubject()!;
        registeredFolder.AddProperty(KnownAttributes.Metadata, typeof(ImmutableDictionary<string, JsonElement>), _ => values, null);
        var metadata = registeredFolder.TryGetProperty(KnownAttributes.Metadata)!;

        // Act
        var shown = (ImmutableDictionary<string, JsonElement>)((IUserPermissions)graph.Permissions).GetValue(metadata)!;

        // Assert
        Assert.False(graph.Permissions.IsVisible(secret.TryGetRegisteredSubject()!));
        Assert.Equal("Folder", shown["navTitle"].GetString());
        Assert.Equal(["Docs"], shown[MetadataKeys.Order].EnumerateArray().Select(name => name.GetString()));
        Assert.Equal(2, values[MetadataKeys.Order].GetArrayLength());
    }

    [Fact]
    public async Task WhenTheChildOrderOfAFolderNamesAChildThePersonIsNotShown_ThenTheValueTheyAreShownLeavesItOut()
    {
        // Arrange
        var role = new AuthorizationRole
        {
            Name = "nosecret",
            Includes = [BuiltInRoles.ReaderName],
            Deny = [new PermissionRule { Paths = ["Folder/Secret/**"], Actions = [PermissionAction.Read] }]
        };
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: [role.Name], customRoles: [role]);
        var folder = new PermissionsTestFolder
        {
            Children = new Dictionary<string, IInterceptorSubject> { ["Docs"] = new PermissionsTestDevice(), ["Secret"] = new PermissionsTestDevice() },
            ChildOrder = ["Secret", "Docs"]
        };
        graph.Root.Children = new Dictionary<string, IInterceptorSubject>(graph.Root.Children) { ["Folder"] = folder };
        var childOrder = folder.TryGetRegisteredSubject()!.TryGetProperty(nameof(PermissionsTestFolder.ChildOrder))!;

        // Act
        var shown = (ImmutableArray<string>)((IUserPermissions)graph.Permissions).GetValue(childOrder)!;

        // Assert
        Assert.Equal<string>(["Docs"], shown);
        Assert.Equal<string>(["Secret", "Docs"], folder.ChildOrder);
    }

    [Fact]
    public async Task WhenTheOrderOfAFolderNamesAChildShownElsewhereThroughAFolderMemberThePersonMayNotRead_ThenTheValueTheyAreShownLeavesItOut()
    {
        // Arrange
        var role = new AuthorizationRole
        {
            Name = "nofolderchildren",
            Includes = [BuiltInRoles.ReaderName],
            Deny = [new PermissionRule { Types = [typeof(PermissionsTestFolder).FullName!], Paths = ["**/" + nameof(PermissionsTestFolder.Children)], Actions = [PermissionAction.Read] }]
        };
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: [role.Name], customRoles: [role]);
        var docs = new PermissionsTestDevice();
        var folder = new PermissionsTestFolder { Children = new Dictionary<string, IInterceptorSubject> { ["Docs"] = docs } };
        graph.Root.Children = new Dictionary<string, IInterceptorSubject>(graph.Root.Children) { ["Folder"] = folder, ["Alias"] = docs };
        var values = ImmutableDictionary<string, JsonElement>.Empty
            .Add(MetadataKeys.Order, JsonSerializer.SerializeToElement(new[] { "Docs" }));
        var registeredFolder = folder.TryGetRegisteredSubject()!;
        registeredFolder.AddProperty(KnownAttributes.Metadata, typeof(ImmutableDictionary<string, JsonElement>), _ => values, null);
        var metadata = registeredFolder.TryGetProperty(KnownAttributes.Metadata)!;

        // Act
        var shown = (ImmutableDictionary<string, JsonElement>)((IUserPermissions)graph.Permissions).GetValue(metadata)!;

        // Assert
        Assert.True(graph.Permissions.IsVisible(docs.TryGetRegisteredSubject()!));
        Assert.False(graph.Permissions.CanRead(registeredFolder.TryGetProperty(nameof(PermissionsTestFolder.Children))!));
        Assert.Empty(shown[MetadataKeys.Order].EnumerateArray());
    }

    // A Markdown page in the root of the graph that is never loaded: only its members are asked.
    private static MarkdownFile AddPage(PermissionsTestGraph graph)
    {
        var typeProvider = new TypeProvider();
        var serializer = new ConfigurableSubjectSerializer(typeProvider, graph.Services);
        var storage = new FluentStorageContainer(new SubjectTypeRegistry(typeProvider), serializer, graph.Services);
        var pathResolver = new SubjectPathResolver(((IInterceptorSubject)graph.Root).Context, () => graph.Root);
        var page = new MarkdownFile(storage, "page.md", new MarkdownContentParser(serializer, pathResolver, typeProvider), serializer);
        graph.Root.Children = new Dictionary<string, IInterceptorSubject>(graph.Root.Children) { ["page.md"] = page };
        return page;
    }
}
