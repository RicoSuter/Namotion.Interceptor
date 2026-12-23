using HomeBlaze.Authorization.Tests.Subjects;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Xunit;

namespace HomeBlaze.Authorization.Tests;

public sealed class AdministratorPrincipalTests : IDisposable
{
    private readonly IInterceptorSubjectContext _context = TestContext.Create();
    private readonly TestRoot _root;
    private readonly AuthorizationService _service;
    private readonly Authorization _authorization = new();
    private readonly TagTestSubject _device = new();

    public AdministratorPrincipalTests()
    {
        _root = new TestRoot(_context)
        {
            Children = new Dictionary<string, IInterceptorSubject> { ["Authorization"] = _authorization, ["Device"] = _device }
        };
        _service = new AuthorizationService(_context, () => _root);
    }

    public void Dispose() => _service.Dispose();

    [Theory]
    [InlineData(BuiltInRoles.OperatorName)]
    [InlineData(TestRoles.AllowAllName)]
    public void WhenAPersonWithoutTheFlagHoldsOperatorOrAllowAll_ThenIsFullAdministratorIsFalse(string roleName)
    {
        // Arrange
        _authorization.ReplaceRoles([TestRoles.AllowAll()]);

        // Act
        var permissions = PrincipalPermissions.Create(_service, [roleName], PrincipalKind.Person, isAdministrator: false);

        // Assert
        Assert.Null(permissions.Principal.Error);
        Assert.False(permissions.Principal.IsFullAdministrator);
        Assert.False(permissions.IsFullAdministrator);
        Assert.False(permissions.CanWrite(GetDeviceMember(nameof(TagTestSubject.Host))));
        Assert.False(permissions.CanInvoke(GetDeviceMember("Configure")));
    }

    [Fact]
    public void WhenAnAdministratorWritesASecret_ThenTheAllowRuleNamingSecretCoversIt()
    {
        // Arrange
        var permissions = TestPrincipals.Administrator(_service);
        var secret = GetDeviceMember(nameof(TagTestSubject.Password));

        // Act
        var decision = permissions.Principal.Policy.Explain(secret, PermissionAction.Write);

        // Assert
        Assert.True(decision.IsAllowed);
        Assert.Equal([MemberTags.Secret], decision.AllowedByRule!.Tags.ToArray());
    }

    [Theory]
    [InlineData(PrincipalKind.Anonymous)]
    [InlineData(PrincipalKind.NonHuman)]
    public void WhenTheFlagIsGivenForAPrincipalOtherThanAPerson_ThenItThrows(PrincipalKind kind)
    {
        // Act & Assert
        Assert.Throws<ArgumentException>(() => PrincipalPermissions.Create(_service, [], kind, isAdministrator: true));
    }

    [Fact]
    public void WhenAnAdministratorHoldsAnInvalidRole_ThenTheyGetNothing()
    {
        // Act
        var permissions = PrincipalPermissions.Create(_service, ["ghost"], PrincipalKind.Person, isAdministrator: true);

        // Assert
        Assert.Same(AuthorizationPolicy.DenyAll, permissions.Principal.Policy);
        Assert.Equal("Role 'ghost' is not defined.", permissions.Principal.Error);
        Assert.False(permissions.IsFullAdministrator);
        Assert.False(permissions.CanRead(GetDeviceMember(nameof(TagTestSubject.Temperature))));
    }

    [Fact]
    public void WhenTheFlagDiffers_ThenThePrincipalsAreCachedApart()
    {
        // Act
        var administrator = _service.GetPrincipal([BuiltInRoles.ReaderName], PrincipalKind.Person, isAdministrator: true);
        var person = _service.GetPrincipal([BuiltInRoles.ReaderName], PrincipalKind.Person, isAdministrator: false);

        // Assert
        Assert.NotSame(administrator, person);
        Assert.Same(administrator, _service.GetPrincipal([BuiltInRoles.ReaderName], PrincipalKind.Person, isAdministrator: true));
        Assert.True(administrator.IsFullAdministrator);
        Assert.False(person.IsFullAdministrator);
    }

    private RegisteredSubjectProperty GetDeviceMember(string name) => _device.TryGetRegisteredSubject()!.TryGetProperty(name)!;
}
