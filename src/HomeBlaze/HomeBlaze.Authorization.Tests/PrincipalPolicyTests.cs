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
    public void WhenAPersonHasTheAdministratorSetting_ThenThePrincipalPolicyIsAFullAdministrator()
    {
        // Act
        var principal = _service.GetPrincipal([BuiltInRoles.OperatorName], PrincipalKind.Person, isAdministrator: true);

        // Assert
        Assert.Null(principal.Error);
        Assert.Equal(PrincipalKind.Person, principal.Kind);
        Assert.True(principal.IsAdministrator);
        Assert.True(principal.IsFullAdministrator);
    }

    [Fact]
    public void WhenANonHumanPrincipalIsAllowedAll_ThenItIsNoFullAdministrator()
    {
        // Arrange
        var authorization = new Authorization(_context);
        authorization.ReplaceRoles([TestRoles.AllowAll()]);

        // Act
        var principal = _service.GetPrincipal([TestRoles.AllowAllName], PrincipalKind.NonHuman, isAdministrator: false);

        // Assert
        Assert.Null(principal.Error);
        Assert.False(principal.IsFullAdministrator);
    }

    [Fact]
    public void WhenTheRolesDoNotCompile_ThenThePolicyDeniesAllWithTheReason()
    {
        // Act
        var principal = _service.GetPrincipal(["ghost"], PrincipalKind.Person, isAdministrator: false);

        // Assert
        Assert.Same(AuthorizationPolicy.DenyAll, principal.Policy);
        Assert.Equal("Role 'ghost' is not defined.", principal.Error);
        Assert.False(principal.IsFullAdministrator);
    }

    [Fact]
    public void WhenTheSameRolesAreAskedTwice_ThenTheSamePrincipalPolicyIsReturned()
    {
        // Act
        var first = _service.GetPrincipal([BuiltInRoles.ReaderName], PrincipalKind.Person, isAdministrator: false);
        var second = _service.GetPrincipal([BuiltInRoles.ReaderName], PrincipalKind.Person, isAdministrator: false);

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
        var principal = _service.GetPrincipal(["family"], PrincipalKind.Person, isAdministrator: false);
        var policy = principal.Policy;

        // Act
        family.Includes = [BuiltInRoles.OperatorName];
        var changed = _service.GetPrincipal(["family"], PrincipalKind.Person, isAdministrator: false);

        // Assert
        Assert.Same(policy, principal.Policy);
        Assert.NotSame(principal, changed);
        Assert.NotSame(policy, changed.Policy);
    }
}
