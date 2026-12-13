using System.Text.Json;
using HomeBlaze.AI.Mcp;
using HomeBlaze.AI.Tests.Agents;
using HomeBlaze.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Mcp;
using Namotion.Interceptor.Mcp.Tools;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Xunit;

namespace HomeBlaze.AI.Tests.Mcp;

/// <summary>
/// Reading the access control members, roles, their rules and users, with a role that names the opt-in tag
/// <see cref="MemberTags.AccessControl"/>: the system rules keep private user details from everyone without the setting
/// "Administrator", the account state from agents and MCP clients, and the whole directory from visitors.
/// </summary>
public sealed class AccessControlReadTests : IDisposable
{
    private const string UserPath = "/Authorization/Users[mom]";

    private static readonly AuthorizationRole SecurityAuditor = new()
    {
        Name = "security-auditor",
        Allow = [new PermissionRule { Tags = [MemberTags.AccessControl], Actions = [PermissionAction.Read] }]
    };

    // Allows every action on the access control members, so that only a system rule can deny one.
    private static readonly AuthorizationRole BroadAuditor = new()
    {
        Name = "broad-auditor",
        Allow = [new PermissionRule { Tags = [MemberTags.AccessControl], Actions = AuthorizationActions.All }]
    };

    private readonly AgentTestRoot _root;
    private readonly Authorization.Authorization _authorization;
    private readonly AuthorizationService _service;

    public AccessControlReadTests()
    {
        _root = new AgentTestRoot(AgentTestContext.CreateContext(withMethodProperties: true));
        _authorization = new Authorization.Authorization();
        _root.Children = new Dictionary<string, IInterceptorSubject> { ["Authorization"] = _authorization };
        _authorization.ReplaceRoles([SecurityAuditor, BroadAuditor]);
        _authorization.ReplaceUsers(
        [
            new UserSnapshot("mom", "mom@example.com", [BuiltInRoles.ReaderName], false, null, true, DateTimeOffset.UnixEpoch, IsBuiltIn: false, HasKey: false, DisplayName: null, IsAdministrator: true)
        ]);
        _service = new AuthorizationService(((IInterceptorSubject)_root).Context, () => _root);
    }

    public void Dispose() => _service.Dispose();

    [Fact]
    public async Task WhenAnAgentWithSecurityAuditorReadsAUser_ThenRolesAndFlagAreReadableButEmailAndMustChangePasswordAreNot()
    {
        // Arrange
        var permissions = PrincipalPermissions.Create(_service, [BuiltInRoles.ReaderName, SecurityAuditor.Name], PrincipalKind.NonHuman, isAdministrator: false);
        var configuration = HomeBlazeMcpConfigurationFactory.Create(
            HomeBlazeMcpConfigurationFactoryTests.CreateServices(), () => _root, new AuthorizationMcpAccessPolicy(() => permissions));
        var getProperty = new McpToolFactory(_root, configuration).CreateTools().Single(tool => tool.Name == "get_property");

        // Act
        var roles = await GetPropertyAsync(getProperty, $"{UserPath}/{nameof(User.Roles)}");
        var flag = await GetPropertyAsync(getProperty, $"{UserPath}/{nameof(User.IsAdministrator)}");
        var email = await GetPropertyAsync(getProperty, $"{UserPath}/{nameof(User.Email)}");
        var mustChangePassword = await GetPropertyAsync(getProperty, $"{UserPath}/{nameof(User.MustChangePassword)}");

        // Assert
        Assert.Equal(BuiltInRoles.ReaderName, roles.GetProperty("value")[0].GetString());
        Assert.True(flag.GetProperty("value").GetBoolean());
        Assert.False(email.TryGetProperty("value", out _));
        Assert.True(email.TryGetProperty("error", out _));
        Assert.False(mustChangePassword.TryGetProperty("value", out _));
        Assert.True(mustChangePassword.TryGetProperty("error", out _));
    }

    [Fact]
    public async Task WhenMcpWithSecurityAuditorReadsEmail_ThenItIsDenied()
    {
        // Arrange
        var services = HomeBlazeMcpConfigurationFactoryTests.CreateServices(services => services
            .AddSingleton(((IInterceptorSubject)_root).Context)
            .AddSingleton(_service)
            .AddSingleton<IMcpClientAccess>(new TestMcpClientAccess(BuiltInRoles.ReaderName, SecurityAuditor.Name)));
        var configuration = McpBuilderExtensions.CreateServerConfiguration(services, () => _root);
        var getProperty = new McpToolFactory(_root, configuration).CreateTools().Single(tool => tool.Name == "get_property");

        // Act
        var roles = await GetPropertyAsync(getProperty, $"{UserPath}/{nameof(User.Roles)}");
        var email = await GetPropertyAsync(getProperty, $"{UserPath}/{nameof(User.Email)}");

        // Assert
        Assert.Equal(BuiltInRoles.ReaderName, roles.GetProperty("value")[0].GetString());
        Assert.False(email.TryGetProperty("value", out _));
        Assert.True(email.TryGetProperty("error", out _));
    }

    [Fact]
    public void WhenAPersonWithoutTheFlagWithSecurityAuditorReadsEmail_ThenItIsDenied()
    {
        // Arrange
        var permissions = PrincipalPermissions.Create(_service, [BuiltInRoles.ReaderName, SecurityAuditor.Name], PrincipalKind.Person, isAdministrator: false);
        var user = _authorization.Users["mom"].TryGetRegisteredSubject()!;

        // Act
        var canReadEmail = permissions.CanRead(user.TryGetProperty(nameof(User.Email))!);
        var canReadRoles = permissions.CanRead(user.TryGetProperty(nameof(User.Roles))!);

        // Assert
        Assert.False(canReadEmail);
        Assert.True(canReadRoles);
        Assert.True(permissions.CanRead(user.TryGetProperty(nameof(User.MustChangePassword))!));
        Assert.False(permissions.CanRead(user.TryGetProperty(nameof(User.LastLogin))!));
        Assert.False(permissions.CanRead(user.TryGetProperty(nameof(User.SignInLockedOutUntil))!));
    }

    [Fact]
    public void WhenAPersonWithoutTheFlagWithSecurityAuditorRunsARoleOperationOrReadsHistory_ThenItIsDenied()
    {
        // Arrange
        var permissions = PrincipalPermissions.Create(_service, [BuiltInRoles.ReaderName, BroadAuditor.Name], PrincipalKind.Person, isAdministrator: false);
        var role = _authorization.Roles[SecurityAuditor.Name].TryGetRegisteredSubject()!;
        var user = _authorization.Users["mom"].TryGetRegisteredSubject()!;

        // Act
        var canEdit = permissions.CanInvoke(role.TryGetProperty("Edit")!);
        var canReadHistory = permissions.CanReadHistory(role.TryGetProperty(nameof(Role.Allow))!);

        // Assert
        Assert.True(permissions.CanRead(role.TryGetProperty(nameof(Role.Allow))!));
        Assert.False(canEdit);
        Assert.False(canReadHistory);
        Assert.False(permissions.CanInvoke(user.TryGetProperty("Lock")!));
        Assert.False(permissions.CanReadHistory(user.TryGetProperty(nameof(User.Roles))!));
    }

    [Fact]
    public void WhenAnonymousHoldsSecurityAuditor_ThenTheDirectoryStaysHidden()
    {
        // Arrange
        var permissions = PrincipalPermissions.Create(_service, [BuiltInRoles.ReaderName, BroadAuditor.Name], PrincipalKind.Anonymous, isAdministrator: false);
        var authorization = _authorization.TryGetRegisteredSubject()!;

        // Act
        var subjects = new[]
        {
            authorization,
            _authorization.Roles[SecurityAuditor.Name].TryGetRegisteredSubject()!,
            _authorization.Users["mom"].TryGetRegisteredSubject()!
        };

        // Assert
        Assert.All(subjects, subject => Assert.False(permissions.IsVisible(subject)));
        Assert.All(subjects.SelectMany(subject => subject.Properties), member => Assert.False(permissions.CanRead(member), member.Name));
    }

    private static async Task<JsonElement> GetPropertyAsync(McpToolInfo getProperty, string path) =>
        JsonSerializer.SerializeToElement(await getProperty.Handler(
            JsonSerializer.SerializeToElement(new { path }), CancellationToken.None));
}
