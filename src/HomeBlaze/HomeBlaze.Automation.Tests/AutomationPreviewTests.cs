using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Automation.Tests.Testing;
using HomeBlaze.Components.Tests.Access;
using HomeBlaze.Components.Abstractions.Expressions;
using HomeBlaze.Components.Abstractions.TimeZones;
using HomeBlaze.Services;
using Namotion.Interceptor.Registry;
using static HomeBlaze.Automation.Tests.Testing.RuleBuilder;

namespace HomeBlaze.Automation.Tests;

public class AutomationPreviewTests
{
    private static Task<AutomationTestHost> StartAsync() => AutomationTestHost.StartAsync(automation =>
        automation.Rules = Keyed(("retract", On("Retract", When("/Weather/Gust > 8"), Invoke("/Blinds/Close")))));

    [Fact]
    public async Task WhenAConditionIsEvaluated_ThenItsResultAndValueAreTheCurrentOnes()
    {
        // Arrange
        await using var host = await StartAsync();
        host.Weather.Gust = 9;

        // Act
        var condition = Evaluate(host.Automation, "retract", "/Weather/Gust > 8", FixedPermissions.Unrestricted);
        var value = Evaluate(host.Automation, "retract", "/Weather/Gust", FixedPermissions.Unrestricted);

        // Assert
        Assert.True(condition.Result);
        Assert.Null(value.Result);
        Assert.Equal(9.0, value.Value);
        Assert.False(string.IsNullOrEmpty(value.Text));
    }

    [Fact]
    public async Task WhenAParsedExpressionAndTemplateAreEvaluatedAgain_ThenTheyHaveTheCurrentValues()
    {
        // Arrange
        await using var host = await StartAsync();
        host.Weather.Gust = 9;
        Assert.True(AutomationValidator.TryParseExpression("/Weather/Gust > 8", allowsEvent: false, out var expression, out var expressionError), expressionError);
        Assert.True(AutomationValidator.TryParseTemplate("Gust {{ /Weather/Gust | raw }}", allowsEvent: false, out var template, out var templateError), templateError);

        // Act
        var before = AutomationPreview.Evaluate(host.Automation, "retract", expression, FixedPermissions.Unrestricted);
        var renderedBefore = AutomationPreview.Render(host.Automation, "retract", template, FixedPermissions.Unrestricted);
        host.Weather.Gust = 5;
        var after = AutomationPreview.Evaluate(host.Automation, "retract", expression, FixedPermissions.Unrestricted);
        var renderedAfter = AutomationPreview.Render(host.Automation, "retract", template, FixedPermissions.Unrestricted);

        // Assert
        Assert.True(before.Result);
        Assert.False(after.Result);
        Assert.Equal("Gust 9", renderedBefore);
        Assert.Equal("Gust 5", renderedAfter);
        Assert.False(AutomationValidator.TryParseExpression("/Weather/Gust >", allowsEvent: false, out _, out var error));
        Assert.NotNull(error);
    }

    [Fact]
    public async Task WhenAValueIsMissing_ThenTheResultIsUnknown()
    {
        // Arrange
        await using var host = await StartAsync();

        // Act
        var preview = Evaluate(host.Automation, "retract", "/Weather/Rain > 0", FixedPermissions.Unrestricted);

        // Assert
        Assert.Null(preview.Result);
        Assert.Null(preview.Value);
    }

    [Fact]
    public async Task WhenARelativePathIsEvaluated_ThenItStartsAtTheSavedRuleAndAtNothingForANewRule()
    {
        // Arrange
        await using var host = await StartAsync();

        // Act
        var saved = Evaluate(host.Automation, "retract", "./Name", FixedPermissions.Unrestricted);
        var unsaved = Evaluate(host.Automation, "new", "./Name", FixedPermissions.Unrestricted);

        // Assert
        Assert.Equal("Retract", saved.Value);
        Assert.Null(unsaved.Value);
        Assert.Null(unsaved.Text);
    }

    [Fact]
    public async Task WhenATemplateIsRendered_ThenItHasTheCurrentValues()
    {
        // Arrange
        await using var host = await StartAsync();
        host.Weather.Gust = 9;

        // Act
        var preview = Render(host.Automation, "retract", "Gust {{ /Weather/Gust | raw }} m/s", FixedPermissions.Unrestricted);

        // Assert
        Assert.Equal("Gust 9 m/s", preview);
    }

    [Fact]
    public async Task WhenTheTargetOfAnActionIsResolved_ThenItIsTheOperation()
    {
        // Arrange
        await using var host = await StartAsync();

        // Act
        var target = AutomationPreview.ResolveTarget(host.Automation, null, "/Blinds/Close");

        // Assert
        Assert.NotNull(target);
        Assert.NotNull(target.TryGetMethodMetadata());
        Assert.Null(AutomationPreview.ResolveTarget(host.Automation, null, "/Blinds/Missing"));
    }

    [Fact]
    public async Task WhenADateIsEvaluatedWithATimeZone_ThenTheTextUsesIt()
    {
        // Arrange
        await using var host = await StartAsync();
        host.Weather.LastUpdated = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
        var zone = new TimeZoneDisplayService();
        zone.SetResolved(TimeZonePreference.Automatic, TimeZoneInfo.CreateCustomTimeZone("plus5", TimeSpan.FromHours(5), "plus5", "plus5"));

        // Act
        var viewer = Evaluate(host.Automation, "retract", "/Weather/LastUpdated", FixedPermissions.Unrestricted, zone);
        var server = Evaluate(host.Automation, "retract", "/Weather/LastUpdated", FixedPermissions.Unrestricted);

        // Assert
        Assert.Contains("+05:00", viewer.Text);
        Assert.NotEqual(viewer.Text, server.Text);
    }

    [Fact]
    public async Task WhenASecretOrExcludedValueIsPreviewed_ThenItIsMissing()
    {
        // Arrange
        await using var host = await StartAsync();
        host.Weather.ApiKey = "secret";
        host.Weather.RawPayload = "payload";

        // Act
        var secret = Evaluate(host.Automation, "retract", "/Weather/ApiKey", FixedPermissions.Unrestricted);
        var excluded = Evaluate(host.Automation, "retract", "/Weather/RawPayload", FixedPermissions.Unrestricted);
        var template = Render(host.Automation, "retract", "{{ /Weather/ApiKey | raw }}|{{ /Weather/RawPayload | raw }}", FixedPermissions.Unrestricted);

        // Assert
        Assert.Null(secret.Value);
        Assert.Null(secret.Text);
        Assert.Null(excluded.Value);
        Assert.DoesNotContain("secret", template);
        Assert.DoesNotContain("payload", template);
    }

    [Fact]
    public async Task WhenTheCallerMayNotReadAValue_ThenThePreviewTreatsItAsMissing()
    {
        // Arrange
        await using var host = await StartAsync();
        host.Weather.Gust = 12345;

        var permissions = new TestUserPermissions { CannotRead = [host.Weather.TryGetRegisteredProperty(nameof(TestSensor.Gust))!] };

        // Act
        var condition = Evaluate(host.Automation, "retract", "/Weather/Gust > 8", permissions);
        var template = Render(host.Automation, "retract", "Gust {{ /Weather/Gust | raw }}", permissions);

        // Assert
        Assert.Null(condition.Result);
        Assert.Null(condition.Value);
        Assert.Null(condition.Text);
        Assert.Equal("Gust ", template);
    }

    [Fact]
    public async Task WhenTheViewerMayNotSeeTheSubjectOfAPath_ThenThePreviewIsMissingTheValue()
    {
        // Arrange
        await using var host = await StartAsync();
        host.Weather.Gust = 12345;
        var permissions = new TestUserPermissions { NotReadable = new(ReferenceEqualityComparer.Instance) { host.Weather } };

        // Act
        var condition = Evaluate(host.Automation, "retract", "/Weather/Gust > 8", permissions);
        var value = Evaluate(host.Automation, "retract", "/Weather/Gust", permissions);
        var template = Render(host.Automation, "retract", "Gust {{ /Weather/Gust | raw }}", permissions);

        // Assert
        Assert.Null(condition.Result);
        Assert.Null(value.Value);
        Assert.Null(value.Text);
        Assert.Equal("Gust ", template);
    }

    [Fact]
    public async Task WhenReadingAValueThrows_ThenThePreviewSaysWhyInsteadOfThrowing()
    {
        // Arrange
        await using var host = await StartAsync();
        host.Weather.Reading = new UnreadableReading();

        // Act
        var value = Evaluate(host.Automation, "retract", "/Weather/Reading", FixedPermissions.Unrestricted);
        var template = Render(host.Automation, "retract", "Reading {{ /Weather/Reading }}", FixedPermissions.Unrestricted);

        // Assert
        Assert.Null(value.Result);
        Assert.Null(value.Value);
        Assert.Equal("cannot be read: The reading is corrupt", value.Text);
        Assert.Equal("cannot be read: The reading is corrupt", template);
    }

    [Fact]
    public async Task WhenTheCallerMayNotReadAValueThatThrows_ThenThePreviewTreatsItAsMissingWithoutReadingIt()
    {
        // Arrange
        await using var host = await StartAsync();
        host.Weather.Reading = new UnreadableReading();

        var permissions = new TestUserPermissions { CannotRead = [host.Weather.TryGetRegisteredProperty(nameof(TestSensor.Reading))!] };

        // Act
        var value = Evaluate(host.Automation, "retract", "/Weather/Reading", permissions);
        var template = Render(host.Automation, "retract", "Reading {{ /Weather/Reading }}", permissions);

        // Assert
        Assert.Null(value.Value);
        Assert.Null(value.Text);
        Assert.Equal("Reading ", template);
    }

    private static ExpressionPreview Evaluate(
        Automation automation, string ruleKey, string expression, IUserPermissions permissions, ITimeZoneDisplay? timeZone = null)
    {
        Assert.True(AutomationValidator.TryParseExpression(expression, allowsEvent: false, out var parsed, out var error), error);
        return AutomationPreview.Evaluate(automation, ruleKey, parsed, permissions, timeZone);
    }

    private static string Render(Automation automation, string ruleKey, string template, IUserPermissions permissions)
    {
        Assert.True(AutomationValidator.TryParseTemplate(template, allowsEvent: false, out var parsed, out var error), error);
        return AutomationPreview.Render(automation, ruleKey, parsed, permissions);
    }
}
