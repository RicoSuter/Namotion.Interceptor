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
/// and no role list of any principal reaches its allow-all role.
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

    [Theory]
    [InlineData(PrincipalKind.NonHuman)]
    [InlineData(PrincipalKind.Person)]
    [InlineData(PrincipalKind.Anonymous)]
    public void WhenARoleListNamesTheAllowAllRole_ThenItIsUnknownAndDeniesEverything(PrincipalKind kind)
    {
        // Arrange
        var displayName = GetMember(_authorization.Users["mom"], nameof(User.DisplayName));

        // Act
        var alone = PrincipalPermissions.Create(_service, [RoleCompiler.AllowAllRoleName], kind, isAdministrator: false);
        var withReader = PrincipalPermissions.Create(_service, [BuiltInRoles.ReaderName, RoleCompiler.AllowAllRoleName], kind, isAdministrator: false);

        // Assert
        Assert.Same(AuthorizationPolicy.DenyAll, alone.Principal.Policy);
        Assert.Contains($"'{RoleCompiler.AllowAllRoleName}'", alone.Principal.Error);
        Assert.Same(AuthorizationPolicy.DenyAll, withReader.Principal.Policy);
        Assert.Contains($"'{RoleCompiler.AllowAllRoleName}'", withReader.Principal.Error);
        Assert.False(alone.CanRead(displayName));
        Assert.False(withReader.CanRead(displayName));
    }

    private static RegisteredSubjectProperty GetMember(IInterceptorSubject subject, string name) =>
        subject.TryGetRegisteredSubject()?.TryGetProperty(name) ?? throw new InvalidOperationException($"Member '{name}' is not registered.");
}
