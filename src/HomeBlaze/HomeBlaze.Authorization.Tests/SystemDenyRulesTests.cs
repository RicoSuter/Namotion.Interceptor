using HomeBlaze.Abstractions.Metadata;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Authorization.Tests.Subjects;
using HomeBlaze.Storage.Files;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Xunit;

namespace HomeBlaze.Authorization.Tests;

/// <summary>
/// One test per row of the system rules: each asks every principal, holding everything its roles can allow, and expects
/// the row to deny exactly its audience.
/// </summary>
public sealed class SystemDenyRulesTests : IDisposable
{
    private readonly IInterceptorSubjectContext _context = TestContext.Create();
    private readonly TestRoot _root;
    private readonly AuthorizationService _service;
    private readonly Authorization _authorization = new();
    private readonly TagTestSubject _device = new();
    private readonly TestAgent _agent = new();
    private readonly MarkdownFile _page = new(null!, "Notes.md", null!, null!);

    public SystemDenyRulesTests()
    {
        _root = new TestRoot(_context)
        {
            Children = new Dictionary<string, IInterceptorSubject>
            {
                ["Authorization"] = _authorization,
                ["Device"] = _device,
                ["Agent"] = _agent,
                ["Notes.md"] = _page
            }
        };
        _authorization.ReplaceRoles([TestRoles.AllowAll()]);
        _authorization.ReplaceUsers(
        [
            new UserSnapshot("mom", "mom@example.com", [TestRoles.AllowAllName], false, null, false, null, IsBuiltIn: false, HasKey: false, DisplayName: null, IsAdministrator: false)
        ]);
        _service = new AuthorizationService(_context, () => _root);
    }

    /// <summary>The principals the rows apply to, each holding everything its roles can allow.</summary>
    public enum Principal
    {
        /// <summary>A signed-in person with the administrator setting.</summary>
        Administrator,

        /// <summary>A signed-in person without the administrator setting.</summary>
        Person,

        /// <summary>A visitor who is not signed in.</summary>
        Anonymous,

        /// <summary>An agent, an automation or an MCP client.</summary>
        NonHuman
    }

    public void Dispose() => _service.Dispose();

    [Theory]
    [InlineData(Principal.Administrator)]
    [InlineData(Principal.Person)]
    [InlineData(Principal.Anonymous)]
    [InlineData(Principal.NonHuman)]
    public void WhenAMemberIsTaggedSecret_ThenReadAndHistoryAreDeniedToEveryone(Principal principal)
    {
        // Arrange
        var policy = GetPolicy(principal);
        var secret = GetMember(_device, nameof(TagTestSubject.Password));

        // Act & Assert
        Assert.False(policy.IsAllowed(secret, PermissionAction.Read));
        Assert.False(policy.IsAllowed(secret, AuthorizationActions.History));
    }

    [Theory]
    [InlineData(Principal.Administrator, false)]
    [InlineData(Principal.Person, true)]
    [InlineData(Principal.Anonymous, true)]
    [InlineData(Principal.NonHuman, true)]
    public void WhenAPrivateDetailOfAUserIsAsked_ThenEveryActionIsDeniedWithoutTheFlag(Principal principal, bool isDenied)
    {
        // Arrange
        var policy = GetPolicy(principal);
        var user = _authorization.Users["mom"];

        // Act & Assert
        foreach (var name in new[] { nameof(User.Email), nameof(User.LastLogin), nameof(User.SignInLockedOutUntil) })
        {
            AssertRow(policy, GetMember(user, name), isDenied, AuthorizationActions.All, PermissionAction.Read);
        }
    }

    [Theory]
    [InlineData(Principal.Administrator, false)]
    [InlineData(Principal.Person, false)]
    [InlineData(Principal.Anonymous, true)]
    [InlineData(Principal.NonHuman, true)]
    public void WhenTheAccountStateOfAUserIsAsked_ThenEveryActionIsDeniedToUnattendedOrAnonymousPrincipals(Principal principal, bool isDenied)
    {
        // Arrange
        var policy = GetPolicy(principal);
        var user = _authorization.Users["mom"];

        // Act & Assert
        foreach (var name in new[] { nameof(User.MustChangePassword), nameof(User.IsLocked), nameof(User.HasKey) })
        {
            AssertRow(policy, GetMember(user, name), isDenied, AuthorizationActions.All, PermissionAction.Read);
        }
    }

    [Theory]
    [InlineData(Principal.Administrator, false)]
    [InlineData(Principal.Person, false)]
    [InlineData(Principal.Anonymous, true)]
    [InlineData(Principal.NonHuman, false)]
    public void WhenAMemberIsTaggedAccessControl_ThenEveryActionIsDeniedToVisitors(Principal principal, bool isDenied)
    {
        // Arrange
        var policy = GetPolicy(principal);
        var role = _authorization.Roles[TestRoles.AllowAllName];
        var user = _authorization.Users["mom"];

        // Act & Assert
        AssertRow(policy, GetMember(_authorization, nameof(Authorization.Users)), isDenied, AuthorizationActions.All, PermissionAction.Read);
        AssertRow(policy, GetMember(role, nameof(Role.Allow)), isDenied, AuthorizationActions.All, PermissionAction.Read);
        AssertRow(policy, GetMember(user, nameof(User.Roles)), isDenied, AuthorizationActions.All, PermissionAction.Read);
        AssertRow(policy, GetMember(user, nameof(User.IsAdministrator)), isDenied, AuthorizationActions.All, PermissionAction.Read);
    }

    [Theory]
    [InlineData(Principal.Administrator)]
    [InlineData(Principal.Person)]
    [InlineData(Principal.Anonymous)]
    [InlineData(Principal.NonHuman)]
    public void WhenAMemberOfTheAuthorizationARoleOrAUserIsWritten_ThenItIsDeniedToEveryone(Principal principal)
    {
        // Arrange
        var policy = GetPolicy(principal);
        var members = GetAccessControlSubjects().SelectMany(subject => subject.Properties).ToList();

        // Act & Assert
        Assert.NotEmpty(members);
        Assert.All(members, member => Assert.False(policy.IsAllowed(member, PermissionAction.Write), member.Name));
    }

    [Theory]
    [InlineData(Principal.Administrator, false)]
    [InlineData(Principal.Person, true)]
    [InlineData(Principal.Anonymous, true)]
    [InlineData(Principal.NonHuman, true)]
    public void WhenAMemberOfTheAuthorizationARoleOrAUserIsRunOrItsHistoryRead_ThenItIsDeniedWithoutTheFlag(Principal principal, bool isDenied)
    {
        // Arrange
        var policy = GetPolicy(principal);
        var members = GetAccessControlSubjects().SelectMany(subject => subject.Properties).ToList();
        var methods = members.Where(member => member.Type == typeof(MethodMetadata)).ToList();
        var values = new[]
        {
            GetMember(_authorization, nameof(Authorization.Roles)),
            GetMember(_authorization.Roles[TestRoles.AllowAllName], nameof(Role.Allow)),
            GetMember(_authorization.Users["mom"], nameof(User.Roles))
        };

        // Act & Assert
        Assert.NotEmpty(methods);
        if (isDenied)
        {
            Assert.All(members, member => Assert.False(policy.IsAllowed(member, AuthorizationActions.Execute), member.Name));
            Assert.All(members, member => Assert.False(policy.IsAllowed(member, AuthorizationActions.History), member.Name));
        }
        else
        {
            Assert.All(methods, method => Assert.True(policy.IsAllowed(method, AuthorizationActions.Execute), method.Name));
            Assert.All(values, value => Assert.True(policy.IsAllowed(value, AuthorizationActions.History), value.Name));
        }
    }

    [Theory]
    [InlineData(Principal.Administrator, false)]
    [InlineData(Principal.Person, true)]
    [InlineData(Principal.Anonymous, true)]
    [InlineData(Principal.NonHuman, true)]
    public void WhenAMemberIsTaggedConfiguration_ThenWriteIsDeniedWithoutTheFlag(Principal principal, bool isDenied)
    {
        // Arrange
        var policy = GetPolicy(principal);

        // Act & Assert
        AssertRow(policy, GetMember(_device, nameof(TagTestSubject.Host)), isDenied, [PermissionAction.Write], PermissionAction.Write);
        AssertRow(policy, GetMember(_device, nameof(TagTestSubject.Password)), isDenied, [PermissionAction.Write], PermissionAction.Write);
        Assert.True(policy.IsAllowed(GetMember(_device, nameof(TagTestSubject.Plain)), PermissionAction.Write));
    }

    [Theory]
    [InlineData(Principal.Administrator, false)]
    [InlineData(Principal.Person, true)]
    [InlineData(Principal.Anonymous, true)]
    [InlineData(Principal.NonHuman, true)]
    public void WhenAnOperationIsTaggedAdministration_ThenExecuteIsDeniedWithoutTheFlag(Principal principal, bool isDenied)
    {
        // Arrange
        var policy = GetPolicy(principal);

        // Act & Assert
        AssertRow(policy, GetMember(_device, "Configure"), isDenied, [AuthorizationActions.Execute], AuthorizationActions.Execute);
        Assert.True(policy.IsAllowed(GetMember(_device, "Start"), AuthorizationActions.Execute));
    }

    [Theory]
    [InlineData(Principal.Administrator, false)]
    [InlineData(Principal.Person, true)]
    [InlineData(Principal.Anonymous, true)]
    [InlineData(Principal.NonHuman, true)]
    public void WhenAMemberIsTaggedSubjects_ThenWriteIsDeniedWithoutTheFlag(Principal principal, bool isDenied)
    {
        // Arrange
        var policy = GetPolicy(principal);

        // Act & Assert
        AssertRow(policy, GetMember(_device, nameof(TagTestSubject.Child)), isDenied, [PermissionAction.Write], PermissionAction.Write);
        AssertRow(policy, GetMember(_root, nameof(TestRoot.Children)), isDenied, [PermissionAction.Write], PermissionAction.Write);
    }

    [Theory]
    [InlineData(Principal.Administrator, false)]
    [InlineData(Principal.Person, false)]
    [InlineData(Principal.Anonymous, true)]
    [InlineData(Principal.NonHuman, true)]
    public void WhenAnOperationIsTaggedRequiresConfirmation_ThenExecuteIsDeniedToUnattendedOrAnonymousPrincipals(Principal principal, bool isDenied)
    {
        // Arrange
        var policy = GetPolicy(principal);

        // Act & Assert
        AssertRow(policy, GetMember(_device, "Reset"), isDenied, [AuthorizationActions.Execute], AuthorizationActions.Execute);
    }

    [Theory]
    [InlineData(Principal.Administrator, false)]
    [InlineData(Principal.Person, false)]
    [InlineData(Principal.Anonymous, false)]
    [InlineData(Principal.NonHuman, true)]
    public void WhenAnOperationIsTaggedRequiresUserInterface_ThenExecuteIsDeniedToAgentsAndMcpClients(Principal principal, bool isDenied)
    {
        // Arrange
        var policy = GetPolicy(principal);

        // Act & Assert
        AssertRow(policy, GetMember(_device, "Pair"), isDenied, [AuthorizationActions.Execute], AuthorizationActions.Execute);
    }

    [Theory]
    [InlineData(Principal.Administrator, false)]
    [InlineData(Principal.Person, false)]
    [InlineData(Principal.Anonymous, true)]
    [InlineData(Principal.NonHuman, true)]
    public void WhenAMemberOfAnAgentIsAsked_ThenEveryActionIsDeniedToUnattendedOrAnonymousPrincipals(Principal principal, bool isDenied)
    {
        // Arrange
        var policy = GetPolicy(principal);
        var agent = _agent.TryGetRegisteredSubject()!;

        // Act & Assert
        Assert.NotEmpty(agent.Properties);
        foreach (var member in agent.Properties)
        {
            AssertRow(policy, member, isDenied, AuthorizationActions.All, PermissionAction.Read);
        }
    }

    [Theory]
    [InlineData(Principal.Administrator, false)]
    [InlineData(Principal.Person, false)]
    [InlineData(Principal.Anonymous, true)]
    [InlineData(Principal.NonHuman, false)]
    public void WhenReplaceTextOrReplaceContentOfAPageIsRun_ThenExecuteIsDeniedToVisitors(Principal principal, bool isDenied)
    {
        // Arrange
        var policy = GetPolicy(principal);

        // Act & Assert
        AssertRow(policy, GetMember(_page, "ReplaceText"), isDenied, [AuthorizationActions.Execute], AuthorizationActions.Execute);
        AssertRow(policy, GetMember(_page, "ReplaceContent"), isDenied, [AuthorizationActions.Execute], AuthorizationActions.Execute);
    }

    [Fact]
    public async Task WhenAnonymousWithOperatorRunsAnOperationRequiringConfirmation_ThenItIsRefused()
    {
        // Arrange
        var visitor = PrincipalPermissions.Create(_service, [BuiltInRoles.OperatorName], PrincipalKind.Anonymous, isAdministrator: false);
        var person = PrincipalPermissions.Create(_service, [BuiltInRoles.OperatorName], PrincipalKind.Person, isAdministrator: false);
        var reset = GetMember(_device, "Reset");

        // Act
        var visitorReset = await visitor.TryInvokeAsync(reset, [], null, CancellationToken.None);
        var personReset = await person.TryInvokeAsync(reset, [], null, CancellationToken.None);
        var visitorStart = await visitor.TryInvokeAsync(GetMember(_device, "Start"), [], null, CancellationToken.None);

        // Assert
        Assert.Equal(PermittedOperationOutcome.Denied, visitorReset.Outcome);
        Assert.Equal(PermittedOperationOutcome.Completed, personReset.Outcome);
        Assert.Equal(PermittedOperationOutcome.Completed, visitorStart.Outcome);
    }

    [Fact]
    public void WhenAnAdministratorWritesASecretThroughTheMaskedInput_ThenItSucceeds()
    {
        // Arrange
        var administrator = TestPrincipals.Administrator(_service);
        var secret = GetMember(_device, nameof(TagTestSubject.Password));

        // Act
        var canSave = administrator.CanAdministerConfiguration(_device);
        var canWrite = administrator.CanWrite(secret);

        // Assert
        Assert.True(canSave);
        Assert.True(canWrite);
        Assert.False(administrator.CanRead(secret));
    }

    // Asserts that the row denies every one of the actions, or else leaves the probe action allowed.
    private static void AssertRow(
        AuthorizationPolicy policy, RegisteredSubjectProperty member, bool isDenied, IEnumerable<PermissionAction> actions, PermissionAction probe)
    {
        if (isDenied)
        {
            foreach (var action in actions)
            {
                Assert.False(policy.IsAllowed(member, action), $"{member.Name}: {action.Name}");
            }
        }
        else
        {
            Assert.True(policy.IsAllowed(member, probe), $"{member.Name}: {probe.Name}");
        }
    }

    private IEnumerable<RegisteredSubject> GetAccessControlSubjects() =>
    [
        _authorization.TryGetRegisteredSubject()!,
        _authorization.Roles[TestRoles.AllowAllName].TryGetRegisteredSubject()!,
        _authorization.Users["mom"].TryGetRegisteredSubject()!
    ];

    // The administrator holds no role, as the setting alone allows everything; every other principal holds allow-all.
    private AuthorizationPolicy GetPolicy(Principal principal)
    {
        var permissions = principal switch
        {
            Principal.Administrator => TestPrincipals.Administrator(_service),
            Principal.Person => PrincipalPermissions.Create(_service, [TestRoles.AllowAllName], PrincipalKind.Person, isAdministrator: false),
            Principal.Anonymous => PrincipalPermissions.Create(_service, [TestRoles.AllowAllName], PrincipalKind.Anonymous, isAdministrator: false),
            _ => PrincipalPermissions.Create(_service, [TestRoles.AllowAllName], PrincipalKind.NonHuman, isAdministrator: false)
        };
        Assert.Null(permissions.Principal.Error);
        return permissions.Principal.Policy;
    }

    private static RegisteredSubjectProperty GetMember(IInterceptorSubject subject, string name) =>
        subject.TryGetRegisteredSubject()?.TryGetProperty(name) ?? throw new InvalidOperationException($"Member '{name}' is not registered.");
}
