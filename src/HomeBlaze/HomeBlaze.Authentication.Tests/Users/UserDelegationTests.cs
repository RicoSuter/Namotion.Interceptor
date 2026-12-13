using HomeBlaze.Authentication.Users;
using HomeBlaze.Authorization;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Xunit;
using AuthorizationSubject = HomeBlaze.Authorization.Authorization;

namespace HomeBlaze.Authentication.Tests.Users;

public sealed class UserDelegationTests : IDisposable
{
    private static readonly string[] ManagerRoles = ["usermanager", "family", "guest"];

    // Kid includes Operator and denies writing below /Heating, so Kid is the role with deny rules of this manager.
    private static readonly string[] KidManagerRoles = ["usermanager", "kid"];

    private readonly AuthorizationService _service;

    public UserDelegationTests()
    {
        var context = TestContext.Create();
        TestRoot? root = null;
        _service = new AuthorizationService(context, () => root);
        var authorization = new AuthorizationSubject();
        root = new TestRoot(context) { Children = new Dictionary<string, IInterceptorSubject> { ["Authorization"] = authorization } };
        authorization.ReplaceRoles(
        [
            new AuthorizationRole { Name = "usermanager", Includes = [BuiltInRoles.OperatorName] },
            new AuthorizationRole { Name = "family" },
            new AuthorizationRole { Name = "guest" },
            new AuthorizationRole { Name = "pantry" },
            new AuthorizationRole { Name = "kitchen", Includes = ["pantry"] },
            new AuthorizationRole
            {
                Name = "kid",
                Includes = [BuiltInRoles.OperatorName],
                Deny = [new PermissionRule { Paths = ["Heating/**"], Actions = [PermissionAction.Write] }]
            }
        ]);
    }

    public void Dispose() => _service.Dispose();

    [Fact]
    public void WhenAManagerAssignsARoleTheyHold_ThenItIsAllowed()
    {
        // Act
        var refusal = UserDelegation.GetRefusal("manager", Person(ManagerRoles), Target("kid", ["guest"]), UserAction.SetRoles, ["guest", "family"]);

        // Assert
        Assert.Null(refusal);
    }

    [Fact]
    public void WhenAManagerAssignsARoleTheyDoNotHold_ThenItIsRefused()
    {
        // Act
        var refusal = UserDelegation.GetRefusal("manager", Person(ManagerRoles), Target("kid", []), UserAction.SetRoles, [BuiltInRoles.EverythingName]);

        // Assert
        Assert.Contains(BuiltInRoles.EverythingName, refusal);
    }

    [Fact]
    public void WhenAManagerHoldsARoleOnlyThroughAnInclude_ThenTheyMayAssignIt()
    {
        // Act
        var refusal = UserDelegation.GetRefusal("manager", Person(ManagerRoles), Target("kid", []), UserAction.SetRoles, [BuiltInRoles.ReaderName]);

        // Assert
        Assert.Null(refusal);
    }

    [Fact]
    public void WhenAManagerChangesTheirOwnRoles_ThenItIsRefused()
    {
        // Act
        var refusal = UserDelegation.GetRefusal("me", Person(ManagerRoles), Target("me", ["usermanager"]), UserAction.SetRoles, ["usermanager", "family"]);

        // Assert
        Assert.NotNull(refusal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhenAPersonResetsTheirOwnPassword_ThenItIsRefusedWithAPointerToTheAccountDialog(bool isFullAdministrator)
    {
        // Arrange
        var actor = isFullAdministrator ? Administrator() : Person(ManagerRoles);

        // Act
        var refusal = UserDelegation.GetRefusal("me", actor, Target("me", [isFullAdministrator ? BuiltInRoles.EverythingName : "usermanager"]), UserAction.Reset, null);

        // Assert
        Assert.Equal(UserDelegation.OwnPasswordResetRefusal, refusal);
    }

    [Theory]
    [InlineData(nameof(UserAction.Remove))]
    [InlineData(nameof(UserAction.Lock))]
    [InlineData(nameof(UserAction.SetRoles))]
    public void WhenAFullAdministratorChangesTheirOwnAccountOtherwise_ThenTheDelegationRulesDoNotRefuseIt(string actionName)
    {
        // Arrange
        var action = Enum.Parse<UserAction>(actionName);

        // Act
        var refusal = UserDelegation.GetRefusal(
            "me", Administrator(), Target("me", [BuiltInRoles.EverythingName]), action,
            action == UserAction.SetRoles ? [BuiltInRoles.ReaderName] : null);

        // Assert
        Assert.Null(refusal);
    }

    [Theory]
    [InlineData(nameof(UserAction.Remove))]
    [InlineData(nameof(UserAction.Lock))]
    [InlineData(nameof(UserAction.Unlock))]
    [InlineData(nameof(UserAction.Reset))]
    [InlineData(nameof(UserAction.SetRoles))]
    public void WhenTheTargetHoldsARoleTheManagerDoesNot_ThenEveryActionIsRefused(string actionName)
    {
        // Arrange
        var action = Enum.Parse<UserAction>(actionName);

        // Act
        var refusal = UserDelegation.GetRefusal(
            "manager", Person(ManagerRoles), Target("admin", [BuiltInRoles.EverythingName]), action, action == UserAction.SetRoles ? ["family"] : null);

        // Assert
        Assert.NotNull(refusal);
    }

    [Theory]
    [InlineData(nameof(UserAction.Remove))]
    [InlineData(nameof(UserAction.Lock))]
    [InlineData(nameof(UserAction.Unlock))]
    [InlineData(nameof(UserAction.Reset))]
    [InlineData(nameof(UserAction.SetRoles))]
    [InlineData(nameof(UserAction.SetDisplayName))]
    public void WhenAManagerActsOnAnAdministratorWithoutRoles_ThenEveryActionIsRefused(string actionName)
    {
        // Arrange
        var action = Enum.Parse<UserAction>(actionName);

        // Act
        var refusal = UserDelegation.GetRefusal(
            "manager", Person(ManagerRoles), Target("admin", [], isAdministrator: true), action, action == UserAction.SetRoles ? [] : null);

        // Assert
        Assert.Equal("Only a full administrator can change an administrator.", refusal);
    }

    [Fact]
    public void WhenAManagerActsOnAUserHoldingARoleTheManagerLacks_ThenTheRefusalNamesTheAssignedRole()
    {
        // Arrange (kitchen includes pantry; the manager holds neither)
        var manager = Person(ManagerRoles);

        // Act
        var refusal = UserDelegation.GetRefusal("manager-id", manager, new UserTarget("kid-id", IsBuiltIn: false, IsAdministrator: false, ["kitchen"]), UserAction.Lock, null);

        // Assert
        Assert.Equal("This user holds roles you do not hold: kitchen.", refusal);
    }

    [Fact]
    public void WhenTheTargetIsABuiltInUserAndTheActorIsNotAFullAdministrator_ThenItIsRefused()
    {
        // Act
        var refusal = UserDelegation.GetRefusal("manager", Person(ManagerRoles), Target("anonymous-id", [], isBuiltIn: true), UserAction.SetRoles, ["family"]);

        // Assert
        Assert.NotNull(refusal);
    }

    [Fact]
    public void WhenTheActorIsAFullAdministrator_ThenDelegationRulesDoNotApply()
    {
        // Act
        var refusal = UserDelegation.GetRefusal(
            "admin", Administrator(), Target("anonymous-id", [], isBuiltIn: true), UserAction.SetRoles, ["guest"]);

        // Assert
        Assert.Null(refusal);
    }

    [Fact]
    public void WhenAManagerWithADenyingRoleAssignsAnIncludedRoleAlone_ThenItIsRefusedWithTheDenyingRole()
    {
        // Act
        var refusal = UserDelegation.GetRefusal(
            "manager", Person(KidManagerRoles), Target("peer", []), UserAction.SetRoles, [BuiltInRoles.OperatorName]);

        // Assert
        Assert.Equal("The assigned roles must include your roles with deny rules: kid.", refusal);
    }

    [Fact]
    public void WhenAManagerWithADenyingRoleAssignsItTogetherWithAnIncludedRole_ThenItIsAllowed()
    {
        // Act
        var refusal = UserDelegation.GetRefusal(
            "manager", Person(KidManagerRoles), Target("peer", []), UserAction.SetRoles, [BuiltInRoles.OperatorName, "kid"]);

        // Assert
        Assert.Null(refusal);
    }

    [Theory]
    [InlineData(nameof(UserAction.Reset))]
    [InlineData(nameof(UserAction.Unlock))]
    [InlineData(nameof(UserAction.SetRoles))]
    public void WhenAManagerWithADenyingRoleActsOnAPeerWithoutIt_ThenItIsRefusedWithTheDenyingRole(string actionName)
    {
        // Arrange
        var action = Enum.Parse<UserAction>(actionName);

        // Act
        var refusal = UserDelegation.GetRefusal(
            "manager", Person(KidManagerRoles), Target("peer", [BuiltInRoles.OperatorName]), action,
            action == UserAction.SetRoles ? ["kid"] : null);

        // Assert
        Assert.Equal("This user does not hold your roles with deny rules: kid.", refusal);
    }

    [Theory]
    [InlineData(nameof(UserAction.Lock))]
    [InlineData(nameof(UserAction.Remove))]
    public void WhenAManagerWithADenyingRoleTakesAccessAwayFromAPeerWithoutIt_ThenItIsAllowed(string actionName)
    {
        // Arrange
        var action = Enum.Parse<UserAction>(actionName);

        // Act
        var refusal = UserDelegation.GetRefusal("manager", Person(KidManagerRoles), Target("peer", [BuiltInRoles.OperatorName]), action, null);

        // Assert
        Assert.Null(refusal);
    }

    [Theory]
    [InlineData(BuiltInRoles.ReaderName)]
    [InlineData(BuiltInRoles.OperatorName)]
    [InlineData(null)]
    public void WhenAManagerWithADenyingRoleOnlyRemovesRolesOfAPeerWithoutIt_ThenItIsAllowed(string? remainingRole)
    {
        // Arrange
        string[] newRoles = remainingRole is null ? [] : [remainingRole];

        // Act
        var refusal = UserDelegation.GetRefusal(
            "manager", Person(KidManagerRoles), Target("peer", [BuiltInRoles.OperatorName]), UserAction.SetRoles, newRoles);

        // Assert
        Assert.Null(refusal);
    }

    [Fact]
    public void WhenAManagerWithADenyingRoleStripsItFromAPeerHoldingIt_ThenItIsRefusedWithTheDenyingRole()
    {
        // Arrange
        var alt = Target("alt", ["kid"]);
        var peer = Target("peer", ["kid", BuiltInRoles.OperatorName]);

        // Act
        var altToOperator = UserDelegation.GetRefusal("manager", Person(KidManagerRoles), alt, UserAction.SetRoles, [BuiltInRoles.OperatorName]);
        var peerToOperator = UserDelegation.GetRefusal("manager", Person(KidManagerRoles), peer, UserAction.SetRoles, [BuiltInRoles.OperatorName]);

        // Assert
        Assert.Equal("The assigned roles must include your roles with deny rules: kid.", altToOperator);
        Assert.Equal("The assigned roles must include your roles with deny rules: kid.", peerToOperator);
    }

    [Fact]
    public void WhenAManagerWithADenyingRoleRemovesRolesOfAPeerHoldingItButKeepsIt_ThenItIsAllowed()
    {
        // Arrange
        var peer = Target("peer", ["kid", BuiltInRoles.OperatorName]);

        // Act
        var toKid = UserDelegation.GetRefusal("manager", Person(KidManagerRoles), peer, UserAction.SetRoles, ["kid"]);
        var toNone = UserDelegation.GetRefusal("manager", Person(KidManagerRoles), peer, UserAction.SetRoles, []);

        // Assert
        Assert.Null(toKid);
        Assert.Null(toNone);
    }

    [Fact]
    public void WhenAFullAdministratorWithADenyingRoleDropsItFromTheirOwnRoles_ThenItIsRefused()
    {
        // Arrange
        var administrator = Administrator("kid");
        var self = Target("admin", [BuiltInRoles.EverythingName, "kid"]);

        // Act
        var refusal = UserDelegation.GetRefusal(
            "admin", administrator, self, UserAction.SetRoles, [BuiltInRoles.EverythingName]);

        // Assert
        Assert.Equal("The assigned roles must include your roles with deny rules: kid.", refusal);
    }

    [Fact]
    public void WhenAManagerWithADenyingRoleGrantsARoleToAPeerWithoutIt_ThenItIsRefusedWithTheDenyingRole()
    {
        // Act
        var refusal = UserDelegation.GetRefusal(
            "manager", Person(KidManagerRoles), Target("peer", [BuiltInRoles.ReaderName]), UserAction.SetRoles,
            [BuiltInRoles.OperatorName]);

        // Assert
        Assert.Equal("This user does not hold your roles with deny rules: kid.", refusal);
    }

    [Fact]
    public void WhenAFullAdministratorWithADenyingRoleRemovesRolesOfABuiltInUser_ThenItIsAllowed()
    {
        // Arrange
        var administrator = Administrator("kid");
        var mcp = Target("mcp-id", [BuiltInRoles.OperatorName], isBuiltIn: true);

        // Act
        var toReader = UserDelegation.GetRefusal("admin", administrator, mcp, UserAction.SetRoles, [BuiltInRoles.ReaderName]);
        var toNone = UserDelegation.GetRefusal("admin", administrator, mcp, UserAction.SetRoles, []);
        var toEverything = UserDelegation.GetRefusal(
            "admin", administrator, mcp, UserAction.SetRoles, [BuiltInRoles.EverythingName]);

        // Assert
        Assert.Null(toReader);
        Assert.Null(toNone);
        Assert.Equal("This user does not hold your roles with deny rules: kid.", toEverything);
    }

    [Fact]
    public void WhenAManagerWithADenyingRoleResetsAPeerHoldingIt_ThenItIsAllowed()
    {
        // Act
        var refusal = UserDelegation.GetRefusal("manager", Person(KidManagerRoles), Target("peer", ["kid"]), UserAction.Reset, null);

        // Assert
        Assert.Null(refusal);
    }

    [Fact]
    public void WhenAManagerWithoutDenyingRolesAssignsAnIncludedRoleAlone_ThenItIsAllowed()
    {
        // Act
        var refusal = UserDelegation.GetRefusal(
            "manager", Person(ManagerRoles), Target("peer", [BuiltInRoles.OperatorName]), UserAction.SetRoles,
            [BuiltInRoles.ReaderName]);

        // Assert
        Assert.Null(refusal);
    }

    [Fact]
    public void WhenAFullAdministratorWithADenyingRoleAssignsRolesWithoutIt_ThenItIsRefused()
    {
        // Arrange
        var administrator = Administrator("kid");

        // Act
        var assignWithout = UserDelegation.GetRefusal(
            "admin", administrator, Target("peer", []), UserAction.SetRoles, [BuiltInRoles.EverythingName]);
        var resetWithout = UserDelegation.GetRefusal("admin", administrator, Target("peer", [BuiltInRoles.OperatorName]), UserAction.Reset, null);
        var assignWith = UserDelegation.GetRefusal("admin", administrator, Target("peer", []), UserAction.SetRoles, ["kid"]);

        // Assert
        Assert.Equal("The assigned roles must include your roles with deny rules: kid.", assignWithout);
        Assert.Equal("This user does not hold your roles with deny rules: kid.", resetWithout);
        Assert.Null(assignWith);
    }

    [Fact]
    public void WhenAManagerWithADenyingRoleActsOnAUserWithoutRoles_ThenItIsAllowed()
    {
        // Act
        var refusal = UserDelegation.GetRefusal("manager", Person(KidManagerRoles), Target("peer", []), UserAction.Reset, null);

        // Assert
        Assert.Null(refusal); // a user without roles may do nothing
    }

    private PrincipalPermissions Person(params string[] roles) => PrincipalPermissions.Create(_service, roles, PrincipalKind.Person, isAdministrator: false);

    private PrincipalPermissions Administrator(params string[] roles) => PrincipalPermissions.Create(_service, roles, PrincipalKind.Person, isAdministrator: true);

    private static UserTarget Target(string id, string[] roles, bool isBuiltIn = false, bool isAdministrator = false) => new(id, isBuiltIn, isAdministrator, roles);
}
