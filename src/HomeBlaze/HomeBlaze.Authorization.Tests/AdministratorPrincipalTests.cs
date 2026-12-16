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
        _authorization.ReplaceUsers(
        [
            new UserSnapshot("mom", null, [], false, null, false, null, IsBuiltIn: false, HasKey: false, DisplayName: null, IsAdministrator: false)
        ]);
        _service = new AuthorizationService(_context, () => _root);
    }

    public void Dispose() => _service.Dispose();

    [Fact]
    public void WhenAPersonHasTheFlag_ThenIsFullAdministratorIsTrue()
    {
        // Act
        var permissions = TestPrincipals.Administrator(_service);

        // Assert
        Assert.Null(permissions.Principal.Error);
        Assert.True(permissions.Principal.IsAdministrator);
        Assert.True(permissions.Principal.IsFullAdministrator);
        Assert.True(permissions.IsFullAdministrator);
        Assert.True(permissions.CanWrite(GetDeviceMember(nameof(TagTestSubject.Host))));
        Assert.True(permissions.CanInvoke(GetDeviceMember("Configure")));
    }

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
    public void WhenAnAdministratorReadsASecret_ThenItIsDenied()
    {
        // Arrange
        var permissions = TestPrincipals.Administrator(_service);
        var secret = GetDeviceMember(nameof(TagTestSubject.Password));

        // Act & Assert
        Assert.False(permissions.CanRead(secret));
        Assert.False(permissions.CanReadHistory(secret));
        Assert.False(permissions.Principal.Policy.IsAllowed(secret, AuthorizationActions.History));
        Assert.True(permissions.CanWrite(secret));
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

    [Fact]
    public void WhenAnAdministratorWritesUserRolesDirectly_ThenItIsDenied()
    {
        // Arrange
        var permissions = TestPrincipals.Administrator(_service);
        var user = _authorization.Users["mom"].TryGetRegisteredSubject()!;
        var authorization = _authorization.TryGetRegisteredSubject()!;

        // Act & Assert
        foreach (var member in user.Properties)
        {
            Assert.False(permissions.Principal.Policy.CanWrite(member), member.Name);
        }

        Assert.False(permissions.CanWrite(user.TryGetProperty(nameof(User.Roles))!));
        Assert.False(permissions.CanWrite(user.TryGetProperty(nameof(User.IsAdministrator))!));
        Assert.False(permissions.Principal.Policy.CanWrite(authorization.TryGetProperty(nameof(Authorization.Roles))!));
        Assert.True(permissions.CanRead(user.TryGetProperty(nameof(User.Roles))!));
        Assert.True(permissions.CanInvoke(user.TryGetProperty("SetRoles")!));
        Assert.True(permissions.CanInvoke(user.TryGetProperty("SetAdministrator")!));
    }

    [Fact]
    public void WhenAnAdministratorReadsTheAuthorizationAndARole_ThenTheyReadTheirMembersWithoutTheTagButNeverWriteThem()
    {
        // Arrange
        _authorization.ReplaceRoles([new AuthorizationRole { Name = "kitchen" }]);
        var permissions = TestPrincipals.Administrator(_service);
        var authorization = _authorization.TryGetRegisteredSubject()!;
        var role = _authorization.Roles["kitchen"].TryGetRegisteredSubject()!;
        var tagProvider = new HomeBlazeMemberTagProvider();

        // Act & Assert
        foreach (var member in authorization.Properties.Concat(role.Properties))
        {
            Assert.Contains(MemberTags.AccessControl, tagProvider.GetTags(member));
            Assert.True(permissions.CanRead(member), member.Name);
            Assert.False(permissions.Principal.Policy.CanWrite(member), member.Name);
        }

        Assert.True(permissions.CanInvoke(role.TryGetProperty("Edit")!));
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
    public void WhenAnAdministratorHoldsARoleWithADenyRule_ThenTheDenyStillWins()
    {
        // Arrange
        _authorization.Roles = new Dictionary<string, Role>
        {
            ["no-temperature"] = new() { Deny = [new PermissionRule { Paths = ["Device/Temperature"], Actions = [PermissionAction.Read] }] }
        };

        // Act
        var permissions = PrincipalPermissions.Create(_service, ["no-temperature"], PrincipalKind.Person, isAdministrator: true);

        // Assert
        Assert.True(permissions.IsFullAdministrator);
        Assert.False(permissions.CanRead(GetDeviceMember(nameof(TagTestSubject.Temperature))));
        Assert.True(permissions.CanRead(GetDeviceMember(nameof(TagTestSubject.Host))));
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

    [Fact]
    public void WhenAdministratorRulesAreAsked_ThenOnlySecretsAndDirectWritesOfAccessControlAreDenied()
    {
        // Act
        var rules = SystemRules.ForAdministrator();

        // Assert
        Assert.Collection(
            rules,
            secret =>
            {
                Assert.Equal([MemberTags.Secret], secret.Tags.ToArray());
                Assert.Equal([PermissionAction.Read, AuthorizationActions.History], secret.Actions.ToArray());
            },
            accessControl =>
            {
                Assert.Equal([typeof(Authorization).FullName!, typeof(Role).FullName!, typeof(User).FullName!], accessControl.Types.ToArray());
                Assert.Equal([PermissionAction.Write], accessControl.Actions.ToArray());
            });
    }

    private RegisteredSubjectProperty GetDeviceMember(string name) => _device.TryGetRegisteredSubject()!.TryGetProperty(name)!;
}
