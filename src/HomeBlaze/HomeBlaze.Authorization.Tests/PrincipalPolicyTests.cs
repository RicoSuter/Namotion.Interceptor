using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Xunit;

namespace HomeBlaze.Authorization.Tests;

public sealed class PrincipalPolicyTests : IDisposable
{
    private readonly IInterceptorSubjectContext _context = TestContext.Create();
    private readonly TestRoot _root;
    private readonly AuthorizationService _service;

    public PrincipalPolicyTests()
    {
        _root = new TestRoot(_context);
        _service = new AuthorizationService(_context, () => _root);
    }

    public void Dispose() => _service.Dispose();

    [Fact]
    public void WhenAPersonHoldsEverything_ThenThePrincipalPolicyHasTheClosureAndIsAFullAdministrator()
    {
        // Act
        var principal = _service.GetPrincipal([BuiltInRoles.EverythingName], PrincipalKind.Person);

        // Assert
        Assert.Null(principal.Error);
        Assert.Equal(PrincipalKind.Person, principal.Kind);
        Assert.True(principal.IsFullAdministrator);
        Assert.Contains(BuiltInRoles.EverythingName, principal.RoleClosure);
        Assert.Empty(principal.RolesWithDenyRules);
    }

    [Fact]
    public void WhenANonHumanPrincipalHoldsEverything_ThenItIsNoFullAdministrator()
    {
        // Act
        var principal = _service.GetPrincipal([BuiltInRoles.EverythingName], PrincipalKind.NonHuman);

        // Assert
        Assert.Null(principal.Error);
        Assert.False(principal.IsFullAdministrator);
    }

    [Fact]
    public void WhenTheRolesDoNotCompile_ThenThePolicyDeniesAllWithTheReason()
    {
        // Act
        var principal = _service.GetPrincipal(["ghost"], PrincipalKind.Person);

        // Assert
        Assert.Same(AuthorizationPolicy.DenyAll, principal.Policy);
        Assert.Equal("Role 'ghost' is not defined.", principal.Error);
        Assert.False(principal.IsFullAdministrator);
    }

    [Fact]
    public void WhenTheSameRolesAreAskedTwice_ThenTheSamePrincipalPolicyIsReturned()
    {
        // Act
        var first = _service.GetPrincipal([BuiltInRoles.ReaderName], PrincipalKind.Person);
        var second = _service.GetPrincipal([BuiltInRoles.ReaderName], PrincipalKind.Person);

        // Assert
        Assert.Same(first, second);
    }

    [Fact]
    public void WhenARoleChangesAfterwards_ThenThePrincipalPolicyAnswersFromItsOwnSnapshot()
    {
        // Arrange
        var family = new Role { Includes = [BuiltInRoles.ReaderName] };
        _root.Children = new Dictionary<string, IInterceptorSubject>
        {
            ["Authorization"] = new Authorization { Roles = new Dictionary<string, Role> { ["family"] = family } }
        };
        var principal = _service.GetPrincipal(["family"], PrincipalKind.Person);

        // Act
        family.Includes = [BuiltInRoles.OperatorName];
        var closure = principal.GetRoleClosure(["family"]);

        // Assert
        Assert.Contains(BuiltInRoles.ReaderName, principal.RoleClosure);
        Assert.Contains(BuiltInRoles.ReaderName, closure);
        Assert.DoesNotContain(BuiltInRoles.OperatorName, closure);
        Assert.Contains(BuiltInRoles.OperatorName, _service.GetPrincipal(["family"], PrincipalKind.Person).RoleClosure);
        Assert.NotSame(principal, _service.GetPrincipal(["family"], PrincipalKind.Person));
    }
}
