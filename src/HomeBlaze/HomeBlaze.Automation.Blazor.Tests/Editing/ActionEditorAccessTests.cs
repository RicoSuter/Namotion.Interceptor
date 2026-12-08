using Bunit;
using HomeBlaze.Automation.Blazor.Editing;
using HomeBlaze.Automation.Blazor.Tests.Testing;
using HomeBlaze.Components.Inputs;
using HomeBlaze.Components.Tests.Access;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Namotion.Interceptor.Registry;

namespace HomeBlaze.Automation.Blazor.Tests.Editing;

/// <summary>
/// The editor of an action shows the inputs of its target only when the viewer may see the target, so that a hidden target
/// looks like a path that leads nowhere.
/// </summary>
public sealed class ActionEditorAccessTests : WidgetAccessTestBase
{
    private const string NoOperationText = "No operation at this path.";

    private readonly Automation _automation;
    private readonly AutomationRule _target = new() { Name = "Target" };

    public ActionEditorAccessTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        // A tick of the preview ticker resolves the target again with the current permissions. With a real clock, a tick on
        // a slow run would hide the inputs of an editor that a test rendered before it took access away.
        Services.AddSingleton<TimeProvider>(new FakeTimeProvider());
        Services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        Services.AddScoped<PreviewTicker>();
        _automation = TestAutomations.CreateRoot(automation => automation.Rules = new Dictionary<string, AutomationRule>
        {
            ["rule"] = new() { Name = "Rule" },
            ["target"] = _target
        });
    }

    private IRenderedComponent<ActionEditor> RenderEditor(string operationPath) =>
        RenderEditor(new InvokeOperationAction { OperationPath = operationPath });

    private IRenderedComponent<ActionEditor> RenderEditor(AutomationAction action) =>
        Render<ActionEditor>(parameters => parameters
            .Add(editor => editor.Value, action)
            .Add(editor => editor.Automation, _automation)
            .Add(editor => editor.RuleKey, "rule")
            .Add(editor => editor.Expressions, new RuleExpressions(_automation, "rule", allowsEvent: false, Permissions))
            .Add(editor => editor.GetPermissions, () => AutomationTargets.GetPermissions(_automation, _automation.Roles)));

    [Fact]
    public void WhenTheViewerMaySeeTheTargetOfAnAction_ThenItsInputsShow()
    {
        // Act
        var rendered = RenderEditor("/Rules[target]/TestNow");

        // Assert
        Assert.NotEmpty(rendered.FindAll("[data-testid='automation-action-arguments']"));
        Assert.DoesNotContain(NoOperationText, rendered.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenTheViewerMayNotSeeTheTargetOfAnAction_ThenItShowsAsAMissingOne()
    {
        // Arrange
        var missing = RenderEditor("/Rules[missing]/TestNow");
        Permissions.NotVisible.Add(_target);

        // Act
        var hidden = RenderEditor("/Rules[target]/TestNow");

        // Assert
        Assert.Empty(missing.FindAll("[data-testid='automation-action-arguments']"));
        Assert.Contains(NoOperationText, missing.Markup, StringComparison.Ordinal);
        Assert.Empty(hidden.FindAll("[data-testid='automation-action-arguments']"));
        Assert.Contains(NoOperationText, hidden.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenARelativePathLeadsToATargetTheViewerMayNotSee_ThenItShowsAsAMissingOne()
    {
        // Arrange
        var shown = RenderEditor("../Rules[target]/TestNow");
        Permissions.NotVisible.Add(_target);

        // Act
        var hidden = RenderEditor("../Rules[target]/TestNow");

        // Assert
        Assert.NotEmpty(shown.FindAll("[data-testid='automation-action-arguments']"));
        Assert.Empty(hidden.FindAll("[data-testid='automation-action-arguments']"));
        Assert.Contains(NoOperationText, hidden.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenTheViewerMayNotReadThePropertyAnActionWrites_ThenItShowsAsAMissingOne()
    {
        // Arrange
        var shown = RenderEditor(new SetPropertyAction { PropertyPath = "/Rules[target]/Name" });
        var missing = RenderEditor(new SetPropertyAction { PropertyPath = "/Rules[target]/Missing" });
        Permissions.CannotRead.Add(_target.TryGetRegisteredSubject()!.TryGetProperty(nameof(AutomationRule.Name))!);

        // Act
        var hidden = RenderEditor(new SetPropertyAction { PropertyPath = "/Rules[target]/Name" });

        // Assert
        Assert.NotEmpty(shown.FindAll("[data-testid='automation-template-field']"));
        Assert.Empty(missing.FindAll("[data-testid='automation-template-field']"));
        Assert.Empty(hidden.FindAll("[data-testid='automation-template-field']"));
        Assert.Equal(
            missing.Find("[data-testid='automation-action-value']").TextContent,
            hidden.Find("[data-testid='automation-action-value']").TextContent);
    }

    [Fact]
    public void WhenThePathToTheTargetReadsAMemberTheViewerMayNotRead_ThenItShowsAsAMissingOne()
    {
        // Arrange
        Permissions.CannotRead.Add(_automation.TryGetRegisteredSubject()!.TryGetProperty(nameof(Automation.Rules))!);

        // Act
        var rendered = RenderEditor("/Rules[target]/TestNow");

        // Assert
        Assert.Empty(rendered.FindAll("[data-testid='automation-action-arguments']"));
        Assert.Contains(NoOperationText, rendered.Markup, StringComparison.Ordinal);
    }
}
