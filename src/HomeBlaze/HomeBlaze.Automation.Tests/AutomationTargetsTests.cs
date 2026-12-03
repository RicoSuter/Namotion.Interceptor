using HomeBlaze.Authorization;
using HomeBlaze.Automation.Tests.Testing;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using static HomeBlaze.Automation.Tests.Testing.RuleBuilder;

namespace HomeBlaze.Automation.Tests;

public sealed class AutomationTargetsTests : IDisposable
{
    private readonly TestGraph _graph = new();
    private readonly TestBlinds _blinds = new();
    private readonly AuthorizationService _service;

    public AutomationTargetsTests()
    {
        _graph.Add("Blinds", _blinds);
        _service = TestAuthorization.CreateService(_graph);
    }

    public void Dispose() => _service.Dispose();

    private RegisteredSubjectProperty Member(string name) => _blinds.TryGetRegisteredProperty(name)!;

    private AuthorizationResult Permissions(params string[] roles) => _service.GetPolicy(roles);

    private string? CallDenial(string member, AuthorizationResult permissions) =>
        AutomationTargets.GetDenial($"/Blinds/{member}", Member(member), permissions, isWrite: false);

    private string? WriteDenial(string member, AuthorizationResult permissions) =>
        AutomationTargets.GetDenial($"/Blinds/{member}", Member(member), permissions, isWrite: true);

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
    public void WhenASystemRuleDenies_ThenTheDenialNamesTheSystemRules()
    {
        // Act
        var permissions = Permissions(BuiltInRoles.EverythingName);

        // Assert
        Assert.Equal("/Blinds/Label: the system rules deny writing it", WriteDenial("Label", permissions));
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
}
