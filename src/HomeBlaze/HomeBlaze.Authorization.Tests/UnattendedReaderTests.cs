using HomeBlaze.Authorization.Internal;
using HomeBlaze.Authorization.Tests.Subjects;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Xunit;

namespace HomeBlaze.Authorization.Tests;

/// <summary>
/// The unattended reader reads every member that the system rules of non-human principals leave, whatever any role allows,
/// never writes, runs or administers, and no role list of any principal reaches its role or the allow-all role of
/// administrators.
/// </summary>
public sealed class UnattendedReaderTests : IDisposable
{
    private readonly IInterceptorSubjectContext _context = TestContext.Create();
    private readonly TestRoot _root;
    private readonly AuthorizationService _service;
    private readonly Authorization _authorization = new();
    private readonly TagTestSubject _device = new();
    private readonly TestAgent _agent = new();

    public UnattendedReaderTests()
    {
        _root = new TestRoot(_context)
        {
            Children = new Dictionary<string, IInterceptorSubject>
            {
                ["Authorization"] = _authorization,
                ["Device"] = _device,
                ["Agent"] = _agent
            }
        };
        _authorization.ReplaceUsers(
        [
            new UserSnapshot("mom", "mom@example.com", [BuiltInRoles.ReaderName], false, null, false, null, IsBuiltIn: false, HasKey: false, DisplayName: "Mom", IsAdministrator: false)
        ]);
        _service = new AuthorizationService(_context, () => _root);
    }

    public void Dispose() => _service.Dispose();

    [Fact]
    public void WhenTheUnattendedReaderReadsAUser_ThenItReadsItsDisplayNameAndRolesButNeitherItsPrivateDetailsNorItsAccountState()
    {
        // Arrange
        var permissions = PrincipalPermissions.CreateUnattendedReader(_service);
        var user = _authorization.Users["mom"];

        // Act
        var readable = new[] { nameof(User.DisplayName), nameof(User.Roles), nameof(User.IsAdministrator), nameof(User.Email), nameof(User.LastLogin), nameof(User.IsLocked), nameof(User.HasKey) }
            .Where(name => permissions.CanRead(GetMember(user, name)))
            .ToArray();

        // Assert
        Assert.Null(permissions.Principal.Error);
        Assert.Equal(PrincipalKind.NonHuman, permissions.Principal.Kind);
        Assert.False(permissions.IsFullAdministrator);
        Assert.Equal([nameof(User.DisplayName), nameof(User.Roles), nameof(User.IsAdministrator)], readable);
    }

    [Fact]
    public void WhenTheUnattendedReaderReadsAgentsAndSecrets_ThenItReadsNeitherWhileItReadsOtherState()
    {
        // Arrange
        var permissions = PrincipalPermissions.CreateUnattendedReader(_service);

        // Act
        var temperature = permissions.CanRead(GetMember(_device, nameof(TagTestSubject.Temperature)));
        var password = permissions.CanRead(GetMember(_device, nameof(TagTestSubject.Password)));
        var agentStatus = permissions.CanRead(GetMember(_agent, nameof(TestAgent.Status)));

        // Assert
        Assert.True(temperature);
        Assert.False(password);
        Assert.False(agentStatus);
    }

    [Fact]
    public void WhenTheUnattendedReaderIsAskedToWriteRunOrAdminister_ThenItsPolicyAndPermissionsRefuse()
    {
        // Arrange
        var permissions = PrincipalPermissions.CreateUnattendedReader(_service);
        var device = _device.TryGetRegisteredSubject()!;
        var temperature = GetMember(_device, nameof(TagTestSubject.Temperature));
        var start = GetMember(_device, "Start");

        // Act
        var canRead = permissions.CanRead(temperature);
        var canWrite = permissions.CanWrite(temperature);
        var canInvoke = permissions.CanInvoke(start);
        var canWriteMetadata = permissions.CanWriteMetadata(device, nameof(TagTestSubject.Temperature));
        var canAdminister = permissions.CanAdminister(temperature);
        var policyAllowsWrite = permissions.Principal.Policy.IsAllowed(temperature, PermissionAction.Write);
        var policyAllowsExecute = permissions.Principal.Policy.IsAllowed(start, AuthorizationActions.Execute);

        // Assert
        Assert.True(canRead);
        Assert.False(canWrite);
        Assert.False(canInvoke);
        Assert.False(canWriteMetadata);
        Assert.False(canAdminister);
        Assert.False(policyAllowsWrite);
        Assert.False(policyAllowsExecute);
    }

    [Theory]
    [InlineData(PrincipalKind.NonHuman, RoleCompiler.AllowAllRoleName)]
    [InlineData(PrincipalKind.Person, RoleCompiler.AllowAllRoleName)]
    [InlineData(PrincipalKind.Anonymous, RoleCompiler.AllowAllRoleName)]
    [InlineData(PrincipalKind.NonHuman, RoleCompiler.UnattendedReaderRoleName)]
    [InlineData(PrincipalKind.Person, RoleCompiler.UnattendedReaderRoleName)]
    [InlineData(PrincipalKind.Anonymous, RoleCompiler.UnattendedReaderRoleName)]
    public void WhenARoleListNamesAnInternalRole_ThenItIsUnknownAndDeniesEverything(PrincipalKind kind, string roleName)
    {
        // Arrange
        var displayName = GetMember(_authorization.Users["mom"], nameof(User.DisplayName));

        // Act
        var alone = PrincipalPermissions.Create(_service, [roleName], kind, isAdministrator: false);
        var withReader = PrincipalPermissions.Create(_service, [BuiltInRoles.ReaderName, roleName], kind, isAdministrator: false);

        // Assert
        Assert.Same(AuthorizationPolicy.DenyAll, alone.Principal.Policy);
        Assert.Contains($"'{roleName}'", alone.Principal.Error);
        Assert.Same(AuthorizationPolicy.DenyAll, withReader.Principal.Policy);
        Assert.Contains($"'{roleName}'", withReader.Principal.Error);
        Assert.False(alone.CanRead(displayName));
        Assert.False(withReader.CanRead(displayName));
    }

    private static RegisteredSubjectProperty GetMember(IInterceptorSubject subject, string name) =>
        subject.TryGetRegisteredSubject()?.TryGetProperty(name) ?? throw new InvalidOperationException($"Member '{name}' is not registered.");
}
