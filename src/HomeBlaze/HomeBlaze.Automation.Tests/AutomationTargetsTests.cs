using HomeBlaze.Authorization;
using HomeBlaze.Automation.Expressions;
using HomeBlaze.Automation.Tests.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using static HomeBlaze.Automation.Tests.Testing.RuleBuilder;

namespace HomeBlaze.Automation.Tests;

public sealed class AutomationTargetsTests : IDisposable
{
    private readonly TestGraph _graph = new();
    private readonly TestBlinds _blinds = new();
    private readonly AutomationRule _rule = new();
    private readonly AuthorizationService _service;

    public AutomationTargetsTests()
    {
        _graph.Add("Blinds", _blinds);
        _service = TestAuthorization.CreateService(_graph);
    }

    public void Dispose() => _service.Dispose();

    private RegisteredSubjectProperty Member(string name) => _blinds.TryGetRegisteredProperty(name)!;

    private const string BlindsWithoutRead = "blinds-without-read";

    private Automation CreateAutomation() =>
        new(_graph.Resolver, TimeProvider.System, _service, new ServiceCollection().BuildServiceProvider(), NullLogger<Automation>.Instance);

    private PrincipalPermissions Permissions(params string[] roles) => AutomationTargets.GetPermissions(_service, roles);

    private string? CallDenial(string member, PrincipalPermissions permissions) =>
        AutomationTargets.GetRefusal($"/Blinds/{member}", Member(member), permissions, isWrite: false, checkRoles: true);

    private string? WriteDenial(string member, PrincipalPermissions permissions) =>
        AutomationTargets.GetRefusal($"/Blinds/{member}", Member(member), permissions, isWrite: true, checkRoles: true);

    [Theory]
    [InlineData("/Blinds/GetPosition", false, "/Blinds/GetPosition is a query, not an operation")]
    [InlineData("/Blinds/Calibrate", false, "/Blinds/Calibrate requires confirmation by a person and cannot be called by an automation")]
    [InlineData("/Blinds/Teach", false, "/Blinds/Teach can only be completed by a person at a user interface and cannot be called by an automation")]
    [InlineData("/Blinds/Position", false, "No operation at /Blinds/Position")]
    [InlineData("/Blinds/Label", true, "/Blinds/Label is configuration, which an automation cannot change")]
    [InlineData("/Blinds/Level", true, "/Blinds/Level is read-only")]
    [InlineData("/Blinds/Close", true, "/Blinds/Close is an operation; call it with an operation action")]
    public void WhenATargetIsWhatAnAutomationNeverDoes_ThenItsRefusalSaysWhyWithOrWithoutRoles(string path, bool isWrite, string expected)
    {
        // Arrange
        var member = _graph.Resolver.ResolveTarget(path, _rule)!;
        var permissions = Permissions(BuiltInRoles.EverythingName);

        // Act
        var withRoles = AutomationTargets.GetRefusal(path, member, permissions, isWrite, checkRoles: true);
        var withoutRoles = AutomationTargets.GetRefusal(path, member, permissions, isWrite, checkRoles: false);

        // Assert
        Assert.Equal(expected, withRoles);
        Assert.Equal(expected, withoutRoles);
    }

    [Fact]
    public void WhenTheRolesDenyAnOperation_ThenTheRefusalNamesTheDenialOnlyWhileTheRolesAreChecked()
    {
        // Arrange
        var member = _graph.Resolver.ResolveTarget("/Blinds/Close", _rule)!;
        var permissions = Permissions(BuiltInRoles.ReaderName);

        // Act
        var checkedRefusal = AutomationTargets.GetRefusal("/Blinds/Close", member, permissions, isWrite: false, checkRoles: true);
        var uncheckedRefusal = AutomationTargets.GetRefusal("/Blinds/Close", member, permissions, isWrite: false, checkRoles: false);

        // Assert
        Assert.Equal("/Blinds/Close: no role of the automation allows calling it", checkedRefusal);
        Assert.Null(uncheckedRefusal);
    }

    [Fact]
    public void WhenAnOperationIsDisabled_ThenItIsRefusedOnlyWhileTheEnabledStateIsChecked()
    {
        // Arrange
        _blinds.IsLocked = true;
        var permissions = Permissions(BuiltInRoles.EverythingName);

        // Act
        var checkedRefusal = AutomationTargets.GetRefusal("/Blinds/Open", Member("Open"), permissions, isWrite: false, checkRoles: true, checkEnabled: true);
        var uncheckedRefusal = AutomationTargets.GetRefusal("/Blinds/Open", Member("Open"), permissions, isWrite: false, checkRoles: true);

        // Assert
        Assert.Equal("/Blinds/Open is disabled", checkedRefusal);
        Assert.Null(uncheckedRefusal);
    }

    [Theory]
    [InlineData("Close", true)]
    [InlineData("Calibrate", false)]
    [InlineData("Teach", false)]
    [InlineData("GetPosition", false)]
    [InlineData("Position", false)]
    public void WhenEverythingIsAllowed_ThenOnlyOperationsWithoutConfirmationOrUserInterfaceCanBeCalled(string member, bool expected)
    {
        // Act
        var canCall = AutomationTargets.CanCall(Member(member), Permissions(BuiltInRoles.EverythingName));

        // Assert
        Assert.Equal(expected, canCall);
    }

    [Theory]
    [InlineData("Position", true)]
    [InlineData("Level", false)]
    [InlineData("Label", false)]
    [InlineData("Close", false)]
    public void WhenEverythingIsAllowed_ThenOnlyWritableStateCanBeWritten(string member, bool expected)
    {
        // Act
        var canWrite = AutomationTargets.CanWrite(Member(member), Permissions(BuiltInRoles.EverythingName));

        // Assert
        Assert.Equal(expected, canWrite);
    }

    [Fact]
    public void WhenTheRoleIsReader_ThenNoCallAndNoWriteIsAllowed()
    {
        // Act
        var permissions = Permissions(BuiltInRoles.ReaderName);

        // Assert
        Assert.Null(permissions.Error);
        Assert.Equal("/Blinds/Close: no role of the automation allows calling it", CallDenial("Close", permissions));
        Assert.Equal("/Blinds/Position: no role of the automation allows writing it", WriteDenial("Position", permissions));
        Assert.False(AutomationTargets.CanCall(Member("Close"), permissions));
        Assert.False(AutomationTargets.CanWrite(Member("Position"), permissions));
    }

    [Fact]
    public void WhenTheRoleIsOperator_ThenOperationsAndStateCanBeCalledAndWritten()
    {
        // Act
        var permissions = Permissions(BuiltInRoles.OperatorName);

        // Assert
        Assert.Null(CallDenial("Close", permissions));
        Assert.Null(WriteDenial("Position", permissions));
        Assert.True(AutomationTargets.CanCall(Member("Close"), permissions));
        Assert.False(AutomationTargets.CanCall(Member("Calibrate"), permissions));
    }

    [Fact]
    public void WhenACustomRoleDeniesAnOperation_ThenTheDenialNamesTheRoleAndOtherOperationsStayAllowed()
    {
        // Arrange
        TestAuthorization.AddRoles(_graph, TestAuthorization.DenyOpen());

        // Act
        var permissions = Permissions(TestAuthorization.StormBlinds);

        // Assert
        Assert.Equal("/Blinds/Open: the role 'storm-blinds' denies calling it", CallDenial("Open", permissions));
        Assert.Null(CallDenial("Close", permissions));
        Assert.False(AutomationTargets.CanCall(Member("Open"), permissions));
        Assert.True(AutomationTargets.CanCall(Member("Close"), permissions));
    }

    [Fact]
    public void WhenTheSystemRulesHideASubject_ThenItsOperationsAreRefusedAsMissing()
    {
        // Arrange
        TestAuthorization.AddRoles(_graph);
        var addRole = _graph.Resolver.ResolveTarget("/Authorization/AddRole", _rule)!;

        // Act
        var refusal = AutomationTargets.GetRefusal("/Authorization/AddRole", addRole, Permissions(BuiltInRoles.EverythingName), isWrite: false, checkRoles: true);

        // Assert
        Assert.Equal("No operation at /Authorization/AddRole", refusal);
    }

    [Theory]
    [InlineData("", "/Blinds/Close: the roles of the automation cannot be used: No roles are assigned.")]
    [InlineData("ghost", "/Blinds/Close: the roles of the automation cannot be used: Role 'ghost' is not defined.")]
    public void WhenTheRolesCannotBeUsed_ThenTheDenialHasTheReasonAndNothingIsAllowed(string role, string expected)
    {
        // Act
        var permissions = role.Length == 0 ? Permissions() : Permissions(role);

        // Assert
        Assert.Equal(expected, CallDenial("Close", permissions));
        Assert.False(AutomationTargets.CanCall(Member("Close"), permissions));
        Assert.False(AutomationTargets.CanWrite(Member("Position"), permissions));
    }

    [Fact]
    public void WhenACustomRoleIsAddedLater_ThenTheNextPermissionsUseIt()
    {
        // Arrange
        var before = Permissions(TestAuthorization.StormBlinds);

        // Act
        TestAuthorization.AddRoles(_graph, TestAuthorization.DenyOpen());
        var after = Permissions(TestAuthorization.StormBlinds);

        // Assert
        Assert.NotNull(before.Error);
        Assert.Null(after.Error);
        Assert.Null(CallDenial("Close", after));
    }

    [Fact]
    public void WhenACustomRoleDeniesAPathPattern_ThenCallsAndWritesUnderThePathAreDenied()
    {
        // Arrange
        TestAuthorization.AddRoles(_graph, TestAuthorization.DenyBlindsPath());

        // Act
        var permissions = Permissions(TestAuthorization.StormBlinds);

        // Assert
        Assert.Equal("/Blinds/Close: the role 'storm-blinds' denies calling it", CallDenial("Close", permissions));
        Assert.Equal("/Blinds/Position: the role 'storm-blinds' denies writing it", WriteDenial("Position", permissions));
    }

    [Fact]
    public void WhenTheRoleGainsADenyOrIsRemoved_ThenTheNextPermissionsRefuseWhatWasAllowed()
    {
        // Arrange
        TestAuthorization.AddRoles(_graph, new AuthorizationRole { Name = TestAuthorization.StormBlinds, Includes = [BuiltInRoles.OperatorName] });
        var allowed = Permissions(TestAuthorization.StormBlinds);

        // Act
        TestAuthorization.AddRoles(_graph, TestAuthorization.DenyOpen());
        var denied = Permissions(TestAuthorization.StormBlinds);
        TestAuthorization.AddRoles(_graph);
        var removed = Permissions(TestAuthorization.StormBlinds);

        // Assert
        Assert.Null(CallDenial("Open", allowed));
        Assert.NotNull(CallDenial("Open", denied));
        Assert.NotNull(removed.Error);
        Assert.False(AutomationTargets.CanCall(Member("Close"), removed));
    }

    [Fact]
    public void WhenTheRolesCannotBeUsed_ThenTheRolesErrorNamesThemOnlyWhileARuleCallsOrWrites()
    {
        // Arrange
        AutomationRule[] calling = [On("Close", When("/Weather/Gust > 8"), Invoke("/Blinds/Close"))];
        AutomationRule[] stateOnly = [On("Night", When("/Weather/Gust > 8"), Enter("Night"))];

        // Act
        var callingError = AutomationTargets.GetRolesError(Permissions(), calling);
        var stateOnlyError = AutomationTargets.GetRolesError(Permissions(), stateOnly);
        var allowedError = AutomationTargets.GetRolesError(Permissions(BuiltInRoles.OperatorName), calling);

        // Assert
        Assert.Equal(
            "The actions that call operations or write properties are refused: the roles of the automation cannot be used: No roles are assigned.",
            callingError);
        Assert.Null(stateOnlyError);
        Assert.Null(allowedError);
    }

    [Fact]
    public void WhenTheSubjectOfATargetIsNotShownToTheAutomation_ThenTheTargetIsRefusedAsMissing()
    {
        // Arrange
        TestAuthorization.AddRoles(_graph, new AuthorizationRole
        {
            Name = BlindsWithoutRead,
            Allow = [new PermissionRule { Paths = ["Blinds/**"], Actions = [AuthorizationActions.Execute, PermissionAction.Write] }]
        });
        var permissions = Permissions(BlindsWithoutRead);

        // Act
        var call = CallDenial("Close", permissions);
        var write = WriteDenial("Position", permissions);
        var configuration = WriteDenial("Label", permissions);
        var confirmation = CallDenial("Calibrate", permissions);
        var configurationWithoutRoles = AutomationTargets.GetRefusal("/Blinds/Label", Member("Label"), permissions, isWrite: true, checkRoles: false);

        // Assert
        Assert.Equal("No operation at /Blinds/Close", call);
        Assert.Equal("No property at /Blinds/Position", write);
        Assert.Equal("No property at /Blinds/Label", configuration);
        Assert.Equal("No operation at /Blinds/Calibrate", confirmation);
        Assert.Equal("/Blinds/Label is configuration, which an automation cannot change", configurationWithoutRoles);
        Assert.False(AutomationTargets.CanCall(Member("Close"), permissions));
    }

    [Fact]
    public void WhenAMemberIsSharedOnlyWithRolesTheAutomationDoesNotHold_ThenTheRefusalSaysItMayNotActOnIt()
    {
        // Arrange
        var device = new TestScopedDevice { ScopeRoles = [BuiltInRoles.EverythingName] };
        _graph.Add("Scoped", device);
        var run = device.TryGetRegisteredProperty(nameof(TestScopedDevice.Run))!;
        var permissions = Permissions(BuiltInRoles.OperatorName);

        // Act
        var refusal = AutomationTargets.GetRefusal("/Scoped/Run", run, permissions, isWrite: false, checkRoles: true);

        // Assert
        Assert.Equal("/Scoped/Run: the automation may not act on it", refusal);
        Assert.False(AutomationTargets.CanCall(run, permissions));
    }

    [Fact]
    public void WhenAnOperationRequiresAdministration_ThenTheSystemRulesRefuseItWhateverTheRolesAllow()
    {
        // Arrange
        var device = new TestScopedDevice();
        _graph.Add("Scoped", device);
        var reset = device.TryGetRegisteredProperty(nameof(TestScopedDevice.Reset))!;
        var permissions = Permissions(BuiltInRoles.EverythingName);

        // Act
        var refusal = AutomationTargets.GetRefusal("/Scoped/Reset", reset, permissions, isWrite: false, checkRoles: true);

        // Assert
        Assert.Equal("/Scoped/Reset: the system rules deny calling it", refusal);
        Assert.False(AutomationTargets.CanCall(reset, permissions));
    }

    [Fact]
    public void WhenATargetDoesNotResolve_ThenTheTargetCheckOfTheEditorPassesIt()
    {
        // Arrange
        using var automation = CreateAutomation();
        var check = AutomationTargets.CreateTargetCheck(automation, Permissions(BuiltInRoles.ReaderName));

        // Act
        var call = check("r", Invoke("/Nothing/Close"));
        var write = check("r", Set("/Nothing/Position", "1"));

        // Assert
        Assert.Null(call);
        Assert.Null(write);
    }

    [Fact]
    public void WhenTheRolesCannotBeUsed_ThenTheTargetCheckOfTheEditorReportsOnlyWhatAnAutomationNeverDoes()
    {
        // Arrange
        using var automation = CreateAutomation();
        var check = AutomationTargets.CreateTargetCheck(automation, Permissions("ghost"));

        // Act
        var call = check("r", Invoke("/Blinds/Close"));
        var write = check("r", Set("/Blinds/Position", "1"));
        var confirmation = check("r", Invoke("/Blinds/Calibrate"));
        var configuration = check("r", Set("/Blinds/Label", "x"));

        // Assert
        Assert.Null(call);
        Assert.Null(write);
        Assert.Equal("/Blinds/Calibrate requires confirmation by a person and cannot be called by an automation", confirmation);
        Assert.Equal("/Blinds/Label is configuration, which an automation cannot change", configuration);
    }
}
