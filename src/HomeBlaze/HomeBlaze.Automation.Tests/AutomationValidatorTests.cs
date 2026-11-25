using HomeBlaze.Authorization;
using HomeBlaze.Automation.Expressions;
using HomeBlaze.Automation.Tests.Testing;
using HomeBlaze.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;

namespace HomeBlaze.Automation.Tests;

public sealed class AutomationValidatorTests : IDisposable
{
    private readonly Automation _automation = new(
        new SubjectPathResolver(InterceptorSubjectContext.Create(), () => null), TimeProvider.System, new AllowAllAutomationAuthorizer(), new ServiceCollection().BuildServiceProvider(), NullLogger<Automation>.Instance);

    public void Dispose() => _automation.Dispose();

    private const string EventOnly = "'event' is only available in event filters and in the arguments of a rule with an event trigger";

    private static AutomationRule Rule(
        string? name = "Storm",
        string expression = "/Weather/Gust > 8",
        string? onlyIf = null,
        AutomationAction[]? actions = null) => new()
    {
        Name = name,
        Mode = AutomationRuleMode.On,
        OnlyIf = onlyIf,
        Triggers = [new PropertyTrigger { Expression = expression }],
        Actions = actions ?? [new InvokeOperationAction { Id = "close", OperationPath = "/Blinds/Close" }]
    };

    [Fact]
    public void WhenTheConfigurationIsValid_ThenThereAreNoErrors()
    {
        // Arrange
        var rules = new Dictionary<string, AutomationRule> { ["a"] = Rule(), ["b"] = Rule("Rain") };

        // Act
        var errors = AutomationValidator.Validate(_automation, [], ["Day", "Night"], "Day", rules, ["b"]);

        // Assert
        Assert.Empty(errors);
    }

    [Fact]
    public void WhenActionsHaveNoIdOrArguments_ThenTheErrorsSayWhatIsMissing()
    {
        // Arrange
        var rules = new Dictionary<string, AutomationRule>
        {
            ["a"] = Rule(actions: [new InvokeOperationAction { Id = null!, OperationPath = "/Blinds/Close", Arguments = null! }, new SetPropertyAction { Id = null! }])
        };

        // Act
        var errors = AutomationValidator.Validate(_automation, [], [], null, rules, []);

        // Assert
        Assert.Contains(errors, error => error.RuleKey == "a" && error.Message.Contains("the arguments are missing", StringComparison.Ordinal));
    }

    [Fact]
    public void WhenARuleIsInvalid_ThenItsErrorsCarryItsKeyWithoutItsName()
    {
        // Arrange
        var rules = new Dictionary<string, AutomationRule> { ["a"] = Rule(onlyIf: "/Weather/Gust >", actions: []) };

        // Act
        var errors = AutomationValidator.Validate(_automation, [], [], null, rules, []);

        // Assert
        Assert.Equal(2, errors.Length);
        Assert.All(errors, error => Assert.Equal("a", error.RuleKey));
        Assert.StartsWith("Only if: ", errors[0].Message);
        Assert.Equal("it has no action", errors[1].Message);
    }

    [Fact]
    public void WhenARuleIsNull_ThenItsKeyReportsAnEmptyRule()
    {
        // Arrange
        var rules = new Dictionary<string, AutomationRule> { ["a"] = null! };

        // Act
        var errors = AutomationValidator.Validate(_automation, [], null!, null, rules, null!);

        // Assert
        Assert.Equal(["it has no trigger", "it has no action"], errors.Select(error => error.Message).ToArray());
        Assert.All(errors, error => Assert.Equal("a", error.RuleKey));
    }

    [Fact]
    public void WhenRulesHaveErrors_ThenTheErrorsFollowTheRuleOrderAndNotTheDictionaryOrder()
    {
        // Arrange
        var rules = new Dictionary<string, AutomationRule>
        {
            ["a"] = Rule(actions: []),
            ["b"] = Rule("Rain", actions: [])
        };

        // Act
        var errors = AutomationValidator.Validate(_automation, [], [], null, rules, ["b", "a"]);

        // Assert
        Assert.Equal(["b", "a"], errors.Select(error => error.RuleKey!).ToArray());
    }

    [Fact]
    public void WhenAStateIsDefinedTwice_ThenTheErrorBelongsToTheAutomation()
    {
        // Act
        var errors = AutomationValidator.Validate(_automation, [], ["Day", "Day"], "Day", new Dictionary<string, AutomationRule>(), []);

        // Assert
        var error = Assert.Single(errors);
        Assert.Null(error.RuleKey);
        Assert.Equal("The state 'Day' is defined twice", error.Message);
    }

    [Fact]
    public void WhenAStateNameStartsOrEndsWithWhiteSpace_ThenItIsAnError()
    {
        // Act
        var errors = AutomationValidator.Validate(_automation, [], [" Day", "Night"], " Day", new Dictionary<string, AutomationRule>(), []);

        // Assert
        var error = Assert.Single(errors);
        Assert.Null(error.RuleKey);
        Assert.Equal("The state ' Day' starts or ends with white space", error.Message);
    }

    [Fact]
    public void WhenTwoRulesHaveTheSameName_ThenTheLaterRuleHasAnError()
    {
        // Arrange
        var rules = new Dictionary<string, AutomationRule> { ["a"] = Rule("Storm"), ["b"] = Rule("storm ") };

        // Act
        var errors = AutomationValidator.Validate(_automation, [], [], null, rules, ["a", "b"]);

        // Assert
        var error = Assert.Single(errors);
        Assert.Equal("b", error.RuleKey);
        Assert.Equal("Another rule is named 'storm'", error.Message);
    }

    [Fact]
    public void WhenTwoActionsOfARuleHaveTheSameId_ThenTheRuleHasAnError()
    {
        // Arrange
        var rules = new Dictionary<string, AutomationRule>
        {
            ["a"] = Rule(actions: [
                new InvokeOperationAction { Id = "close", OperationPath = "/Blinds/Close" },
                new InvokeOperationAction { Id = "close", OperationPath = "/Blinds/Open" }])
        };

        // Act
        var errors = AutomationValidator.Validate(_automation, [], [], null, rules, []);

        // Assert
        var error = Assert.Single(errors);
        Assert.Equal("a", error.RuleKey);
        Assert.Equal("The action id 'close' is used 2 times", error.Message);
    }

    [Fact]
    public void WhenTheRolesCannotBeUsedAndARuleCallsAnOperation_ThenTheAutomationHasTheRolesError()
    {
        // Arrange
        using var automation = new Automation(
            new SubjectPathResolver(InterceptorSubjectContext.Create(), () => null),
            TimeProvider.System,
            new RecordingAuthorizer(new DenyingPermissions("the roles of the automation cannot be used: No roles are assigned.")),
            new ServiceCollection().BuildServiceProvider(),
            NullLogger<Automation>.Instance);
        var calling = new Dictionary<string, AutomationRule> { ["a"] = Rule() };
        var stateOnly = new Dictionary<string, AutomationRule> { ["a"] = Rule(actions: [new ChangeStateAction { Id = "night", TargetState = "Night" }]) };

        // Act
        var callingErrors = AutomationValidator.Validate(automation, [], ["Night"], "Night", calling, []);
        var stateOnlyErrors = AutomationValidator.Validate(automation, [], ["Night"], "Night", stateOnly, []);

        // Assert
        var error = Assert.Single(callingErrors);
        Assert.Null(error.RuleKey);
        Assert.Equal(
            "The actions that call operations or write properties are refused: the roles of the automation cannot be used: No roles are assigned.",
            error.Message);
        Assert.Empty(stateOnlyErrors);
    }

    [Fact]
    public async Task WhenTheRolesOfAnEditDenyAResolvedTarget_ThenTheRuleHasTheDenial()
    {
        // Arrange
        await using var host = await AutomationTestHost.StartAsync(_ => { }, authorizer: graph => TestAuthorization.Create(graph));
        var rules = new Dictionary<string, AutomationRule> { ["a"] = Rule() };

        // Act
        var reader = AutomationValidator.Validate(host.Automation, [BuiltInRoles.ReaderName], [], null, rules, []);
        var operatorErrors = AutomationValidator.Validate(host.Automation, [BuiltInRoles.OperatorName], [], null, rules, []);

        // Assert
        var error = Assert.Single(reader);
        Assert.Equal("a", error.RuleKey);
        Assert.Equal("action 'close': /Blinds/Close: no role of the automation allows calling it", error.Message);
        Assert.Empty(operatorErrors);
    }

    [Fact]
    public async Task WhenARuleIsNotSavedYet_ThenItsRelativeTargetsAreNotCheckedAndThoseOfASavedRuleAre()
    {
        // Arrange
        await using var host = await AutomationTestHost.StartAsync(
            automation => automation.Rules = new Dictionary<string, AutomationRule> { ["saved"] = Rule() },
            authorizer: graph => TestAuthorization.Create(graph));
        var reset = new AutomationAction[] { new InvokeOperationAction { Id = "reset", OperationPath = "../ResetState" } };
        var rules = new Dictionary<string, AutomationRule> { ["saved"] = Rule(actions: reset), ["new"] = Rule("New", actions: reset) };

        // Act
        var errors = AutomationValidator.Validate(host.Automation, [BuiltInRoles.ReaderName], [], null, rules, []);

        // Assert
        var error = Assert.Single(errors);
        Assert.Equal("saved", error.RuleKey);
        Assert.Equal("action 'reset': ../ResetState: no role of the automation allows calling it", error.Message);
    }

    [Theory]
    [InlineData("event/Gesture == Release", true, null)]
    [InlineData("event/Gesture == Release", false, EventOnly)]
    public void WhenAnExpressionIsValidated_ThenTheVariableRulesOfAutomationsApply(string expression, bool allowsEvent, string? expected)
    {
        // Act
        AutomationValidator.TryParseExpression(expression, allowsEvent, out _, out var error);

        // Assert
        Assert.Equal(expected, error);
    }

    [Theory]
    [InlineData("time == 7h", true, true)]
    [InlineData("time != 7h", true, true)]
    [InlineData("/Door/OpenedAt == now", true, true)]
    [InlineData("now - ./LastTriggeredAt == 30m and /Weather/Gust > 8", true, true)]
    [InlineData("now > /Door/Deadline", false, true)]
    [InlineData("../StateEnteredAt + 10m < now", false, true)]
    [InlineData("time >= 7h", false, false)]
    [InlineData("time >= 8h30m and time < 21h30m", false, false)]
    [InlineData("now - ./LastTriggeredAt > 30m", false, false)]
    [InlineData("(/Weather/WS90/LastUpdated == null or now - /Weather/WS90/LastUpdated > 15m)", false, false)]
    [InlineData("/Living/Heating/Mode == \"time\"", false, false)]
    [InlineData("/Weather/Gust > 8", false, false)]
    [InlineData("time ==", false, false)]
    public void WhenAConditionReadsTheClock_ThenTheHintsNameAnEqualityAndAConditionCheckedEverySecond(string condition, bool hasEqualityHint, bool hasEverySecondHint)
    {
        // Act
        var hints = AutomationValidator.GetConditionHints(condition);

        // Assert
        Assert.Equal(hasEqualityHint, hints.Contains(ConditionHints.ClockEquality));
        Assert.Equal(hasEverySecondHint, hints.Contains(ConditionHints.EverySecond));
        Assert.Equal(Convert.ToInt32(hasEqualityHint) + Convert.ToInt32(hasEverySecondHint), hints.Length);
    }

    [Fact]
    public void WhenATemplateIsValidated_ThenItsExpressionsAreChecked()
    {
        // Act
        var isValid = AutomationValidator.TryParseTemplate("Gust {{ /Weather/Gust }} m/s", allowsEvent: false, out _, out var valid);
        var isInvalid = !AutomationValidator.TryParseTemplate("Gust {{ event/Gust }}", allowsEvent: false, out _, out var invalid);

        // Assert
        Assert.True(isValid);
        Assert.Null(valid);
        Assert.True(isInvalid);
        Assert.Equal(EventOnly, invalid);
    }

    [Fact]
    public void WhenTheRuleKeysAreRequested_ThenTheyFollowTheRuleOrderAndThenTheKeys()
    {
        // Arrange
        var graph = new TestGraph();
        using var automation = new Automation(
            graph.Resolver, TimeProvider.System, new AllowAllAutomationAuthorizer(), new ServiceCollection().BuildServiceProvider(), NullLogger<Automation>.Instance)
        {
            Rules = new Dictionary<string, AutomationRule> { ["b"] = Rule("B"), ["a"] = Rule("A"), ["c"] = Rule("C") },
            RuleOrder = ["c", "missing"]
        };

        // Act
        var rules = automation.GetRulesInOrder();

        // Assert
        Assert.Equal(["c", "a", "b"], rules.Select(pair => pair.Key).ToArray());
        Assert.All(rules, pair => Assert.Same(automation.Rules[pair.Key], pair.Value));
    }
}
