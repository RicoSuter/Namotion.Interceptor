using HomeBlaze.AI.Mcp;
using HomeBlaze.Authentication.Internal;
using HomeBlaze.Authorization;
using Namotion.Interceptor.Authorization;
using Xunit;

namespace HomeBlaze.Authentication.Tests;

public class FullAdministratorsTests
{
    private readonly AuthorizationService _service = CreateService();

    [Fact]
    public void WhenTheOtherAdministratorAlsoHoldsAnUnknownRole_ThenLockingTheLastUsableOneIsRefused()
    {
        // Arrange
        List<AuthorizationRole> roles = [];
        PersonRoleSet[] current = [Person(BuiltInRoles.EverythingName), Person(BuiltInRoles.EverythingName, "ghost")];
        PersonRoleSet[] candidate = [Person(BuiltInRoles.EverythingName) with { IsLockedByAdministrator = true }, current[1]];

        // Act
        var error = FullAdministrators.GetRemovalError(_service, roles, roles, current, candidate);

        // Assert
        Assert.NotNull(error);
    }

    [Fact]
    public void WhenTheOtherAdministratorAlsoHoldsARoleThatDoesNotCompile_ThenLockingTheLastUsableOneIsRefused()
    {
        // Arrange
        List<AuthorizationRole> roles = [BadPatternRole("broken")];
        PersonRoleSet[] current = [Person(BuiltInRoles.EverythingName), Person(BuiltInRoles.EverythingName, "broken")];
        PersonRoleSet[] candidate = [Person(BuiltInRoles.EverythingName) with { IsLockedByAdministrator = true }, current[1]];

        // Act
        var error = FullAdministrators.GetRemovalError(_service, roles, roles, current, candidate);

        // Assert
        Assert.NotNull(error);
    }

    [Fact]
    public void WhenTheRoleOfTheOnlyAdministratorWouldNotCompile_ThenTheChangeIsRefused()
    {
        // Arrange
        List<AuthorizationRole> current = [new AuthorizationRole { Name = "admins", Includes = [BuiltInRoles.EverythingName] }];
        List<AuthorizationRole> candidate = [BadPatternRole("admins") with { Includes = [BuiltInRoles.EverythingName] }];
        PersonRoleSet[] people = [Person("admins")];

        // Act
        var error = FullAdministrators.GetRemovalError(_service, current, candidate, people, people);

        // Assert
        Assert.NotNull(error);
    }

    [Fact]
    public void WhenAnotherUsableAdministratorRemains_ThenLockingOneIsAllowed()
    {
        // Arrange
        List<AuthorizationRole> roles = [new AuthorizationRole { Name = "admins", Includes = [BuiltInRoles.EverythingName] }];
        PersonRoleSet[] current = [Person(BuiltInRoles.EverythingName), Person("admins")];
        PersonRoleSet[] candidate = [Person(BuiltInRoles.EverythingName) with { IsLockedByAdministrator = true }, current[1]];

        // Act
        var error = FullAdministrators.GetRemovalError(_service, roles, roles, current, candidate);

        // Assert
        Assert.Null(error);
    }

    [Fact]
    public void WhenNoUsableAdministratorExistsNow_ThenNothingIsRefused()
    {
        // Arrange
        List<AuthorizationRole> roles = [];
        PersonRoleSet[] current = [Person(BuiltInRoles.EverythingName, "ghost")];
        PersonRoleSet[] candidate = [Person(BuiltInRoles.ReaderName)];

        // Act
        var error = FullAdministrators.GetRemovalError(_service, roles, roles, current, candidate);

        // Assert
        Assert.Null(error);
    }

    [Fact]
    public void WhenTheLastFullAdministratorWouldGetARoleThatDeniesAdminister_ThenItIsRefused()
    {
        // Arrange
        List<AuthorizationRole> roles = [NoAdministrationRole()];
        PersonRoleSet[] current = [Person(BuiltInRoles.EverythingName)];
        PersonRoleSet[] candidate = [Person(BuiltInRoles.EverythingName, NoAdministrationRole().Name)];

        // Act
        var error = FullAdministrators.GetRemovalError(_service, roles, roles, current, candidate);

        // Assert
        Assert.NotNull(error);
    }

    [Theory]
    [InlineData("demote")]
    [InlineData("remove")]
    [InlineData("lock")]
    public void WhenTheOnlyOtherUserWithEverythingHasARoleThatDeniesAdminister_ThenTheyDoNotCount(string change)
    {
        // Arrange
        List<AuthorizationRole> roles = [NoAdministrationRole()];
        var administrator = Person(BuiltInRoles.EverythingName);
        var denied = Person(BuiltInRoles.EverythingName, NoAdministrationRole().Name);
        PersonRoleSet[] current = [administrator, denied];
        PersonRoleSet[] candidate = change switch
        {
            "demote" => [Person(BuiltInRoles.OperatorName), denied],
            "remove" => [denied],
            _ => [administrator with { IsLockedByAdministrator = true }, denied]
        };

        // Act
        var error = FullAdministrators.GetRemovalError(_service, roles, roles, current, candidate);

        // Assert
        Assert.NotNull(error);
    }

    private static PersonRoleSet Person(params string[] roleNames) => new(roleNames, IsLockedByAdministrator: false);

    // A path pattern that starts with the separator, which does not compile.
    private static AuthorizationRole BadPatternRole(string name) => new()
    {
        Name = name,
        Allow = [new PermissionRule { Paths = ["/Home/**"], Actions = [PermissionAction.Read] }]
    };

    // Denies administer on one branch only, which still takes full administration away.
    private static AuthorizationRole NoAdministrationRole() => new()
    {
        Name = "noadmin",
        Deny = [new PermissionRule { Paths = ["Heating/**"], Actions = [AuthorizationActions.Administer] }]
    };

    private static AuthorizationService CreateService()
    {
        var context = TestContext.Create();
        var root = new TestRoot(context);
        return new AuthorizationService(context, () => root);
    }
}
