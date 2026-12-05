using HomeBlaze.Authorization;
using HomeBlaze.Automation.Runtime;
using HomeBlaze.Automation.Tests.Testing;
using static HomeBlaze.Automation.Tests.Testing.RuleBuilder;

namespace HomeBlaze.Automation.Tests.Runtime;

public class ActionTargetCheckTests
{
    private readonly TestGraph _graph = new();
    private readonly AutomationRule _rule = new();

    public ActionTargetCheckTests() => _graph.Add("Blinds", new TestBlinds());

    private ActionTargetCheck Create(params string[] roles) => new(_graph.Resolver, TestAuthorization.Shared.GetPolicy(roles), _ => _rule);

    [Theory]
    [InlineData("/Nothing/Close")]
    [InlineData("./Close")]
    public void WhenATargetDoesNotResolve_ThenItIsNotCheckableYet(string path)
    {
        // Act
        var error = Create(BuiltInRoles.ReaderName).Check("r", Invoke(path));

        // Assert
        Assert.Null(error);
    }

    [Fact]
    public void WhenResolvedTargetsAreWhatAnAutomationNeverDoes_ThenEachHasItsError()
    {
        // Arrange
        var check = Create(BuiltInRoles.EverythingName);

        // Act
        var query = check.Check("r", Invoke("/Blinds/GetPosition"));
        var confirmation = check.Check("r", Invoke("/Blinds/Calibrate"));
        var userInterface = check.Check("r", Invoke("/Blinds/Teach"));
        var property = check.Check("r", Invoke("/Blinds/Position"));
        var configuration = check.Check("r", Set("/Blinds/Label", "x"));
        var readOnly = check.Check("r", Set("/Blinds/Level", "1"));

        // Assert
        Assert.Equal("/Blinds/GetPosition is a query, not an operation", query);
        Assert.Equal("/Blinds/Calibrate requires confirmation by a person and cannot be called by an automation", confirmation);
        Assert.Equal("/Blinds/Teach can only be completed by a person at a user interface and cannot be called by an automation", userInterface);
        Assert.Equal("No operation at /Blinds/Position", property);
        Assert.Equal("/Blinds/Label is configuration, which an automation cannot change", configuration);
        Assert.Equal("/Blinds/Level is read-only", readOnly);
    }

    [Fact]
    public void WhenTheRolesDenyAResolvedTarget_ThenTheDenialIsTheError()
    {
        // Arrange
        var check = Create(BuiltInRoles.ReaderName);

        // Act
        var call = check.Check("r", Invoke("/Blinds/Close"));
        var write = check.Check("r", Set("/Blinds/Position", "1"));

        // Assert
        Assert.Equal("/Blinds/Close: no role of the automation allows calling it", call);
        Assert.Equal("/Blinds/Position: no role of the automation allows writing it", write);
    }

    [Fact]
    public void WhenTheRolesCannotBeUsed_ThenOnlyWhatAnAutomationNeverDoesIsAnError()
    {
        // Arrange
        var check = Create("ghost");

        // Act
        var call = check.Check("r", Invoke("/Blinds/Close"));
        var confirmation = check.Check("r", Invoke("/Blinds/Calibrate"));

        // Assert
        Assert.Null(call);
        Assert.Equal("/Blinds/Calibrate requires confirmation by a person and cannot be called by an automation", confirmation);
    }
}
