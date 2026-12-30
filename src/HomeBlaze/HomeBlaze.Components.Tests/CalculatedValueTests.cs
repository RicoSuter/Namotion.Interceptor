using Bunit;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Authorization;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components.Abstractions;
using HomeBlaze.Components.Abstractions.TimeZones;
using HomeBlaze.Components.Components;
using HomeBlaze.Components.Inputs;
using HomeBlaze.Components.Tests.Models;
using HomeBlaze.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking;
using Xunit;

namespace HomeBlaze.Components.Tests;

// Owns the bUnit context, see EditorTestContext of the tests of the virtual editors: xUnit would dispose a base class
// synchronously, which the popover services of MudBlazor do not support.
public class CalculatedValueTests : IAsyncLifetime
{
    private const string FieldText = "[data-testid=calculated-value-expression-text]";

    private readonly BunitContext _context = new();
    private readonly SubjectPathResolver _resolver = new(InterceptorSubjectContext.Create(), () => null);
    private readonly AuthorizationService _authorization = new(InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry(), () => null);

    public CalculatedValueTests()
    {
        _context.JSInterop.Mode = JSRuntimeMode.Loose;
        _context.Services.AddMudServices();
        _context.Services.AddSingleton<IUserPermissions>(FixedPermissions.Unrestricted);
        _context.Services.AddSingleton(TimeProvider.System);
        _context.Services.AddSingleton(_resolver);
        _context.Services.AddScoped<PreviewTicker>();
        _context.Services.AddScoped<ITimeZoneDisplay, TimeZoneDisplayService>();
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await _context.DisposeAsync();
        _authorization.Dispose();
    }

    private CalculatedValue CreateValue(string? expression, StateUnit unit = StateUnit.Default) =>
        new(_resolver, _authorization) { Expression = expression, Unit = unit };

    private IRenderedComponent<CalculatedValueWidget> RenderWidget(CalculatedValue value, bool isEditing) =>
        _context.Render<CalculatedValueWidget>(parameters => parameters
            .Add(widget => widget.Subject, value)
            .Add(widget => widget.IsEditing, isEditing)
            .AddCascadingValue(new WidgetSelection()));

    private IRenderedComponent<CalculatedValueEditComponent> RenderEditor(CalculatedValue value, bool isCreating = false)
    {
        _context.Render<MudPopoverProvider>();
        return _context.Render<CalculatedValueEditComponent>(parameters => parameters
            .Add(editor => editor.Subject, value)
            .Add(editor => editor.IsCreating, isCreating));
    }

    [Theory]
    [InlineData("1 + 1")]
    [InlineData("/Missing/Power")]
    public void WhenAValueWithoutErrorIsViewed_ThenItsWidgetRendersNothingAtAll(string expression)
    {
        // Act
        var widget = RenderWidget(CreateValue(expression), isEditing: false);

        // Assert: also no white space, which would give the wrapper a box
        Assert.Equal(string.Empty, widget.Markup);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhenTheExpressionHasAnError_ThenTheWidgetShowsItInEveryMode(bool isEditing)
    {
        // Act
        var widget = RenderWidget(CreateValue("1 + 1 | raw"), isEditing);

        // Assert
        Assert.Equal(
            "Expression: A calculated value takes no pipes",
            widget.Find("[data-testid=widget-argument-error]").TextContent.Trim());
    }

    [Fact]
    public void WhenThePageIsEdited_ThenTheWidgetIsAChip()
    {
        // Act
        var widget = RenderWidget(CreateValue("1 + 1"), isEditing: true);

        // Assert
        Assert.Equal("CalculatedValue", widget.Find("[data-testid=invisible-widget-chip]").TextContent.Trim());
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("1 +", false)]
    [InlineData("1 | raw", false)]
    [InlineData("value", false)]
    [InlineData("1 + 1", true)]
    public void WhenTheEditorOpens_ThenItIsValidOnlyWithAnExpressionWithoutMistake(string? expression, bool expected)
    {
        // Act
        var editor = RenderEditor(CreateValue(expression));

        // Assert
        Assert.Equal(expected, editor.Instance.IsValid);
        Assert.False(editor.Instance.IsDirty);
    }

    [Fact]
    public async Task WhenTheExpressionIsEditedAndSaved_ThenTheValueHasTheNewExpressionAndKeepsTheUnit()
    {
        // Arrange
        var value = CreateValue("1 + 1", StateUnit.Watt);
        var editor = RenderEditor(value);

        // Act
        await editor.Find(FieldText).InputAsync(" 2 * 4 ");
        var isDirty = editor.Instance.IsDirty;
        var beforeSave = value.Expression;
        await editor.InvokeAsync(() => editor.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.True(isDirty);
        Assert.Equal("1 + 1", beforeSave);
        Assert.Equal(8m, value.Value);
        Assert.Equal(StateUnit.Watt, value.Unit);
        Assert.False(editor.Instance.IsDirty);
    }

    [Theory]
    [InlineData(StateUnit.Watt, StateUnit.Watt)]
    [InlineData(null, StateUnit.Default)]
    public async Task WhenAUnitIsChosenOrCleared_ThenTheValueHasIt(StateUnit? chosen, StateUnit expected)
    {
        // Arrange
        var value = CreateValue("1 + 1", StateUnit.Hertz);
        var editor = RenderEditor(value);
        var select = editor.FindComponent<MudSelect<StateUnit?>>();

        // Act
        await editor.InvokeAsync(() => select.Instance.ValueChanged.InvokeAsync(chosen));
        var isDirty = editor.Instance.IsDirty;
        await editor.InvokeAsync(() => editor.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.True(isDirty);
        Assert.Equal(expected, value.Unit);
    }

    [Theory]
    [InlineData("1 + 1", false, "Result now: 2")]
    [InlineData("1 + 1", true, "Result now: 2")]
    [InlineData("/Missing/Power", true, "Result now: no value")]
    public void WhenTheExpressionCanBeEvaluated_ThenTheEditorShowsTheResult(string expression, bool isCreating, string expected)
    {
        // Act
        var editor = RenderEditor(CreateValue(expression), isCreating);

        // Assert
        Assert.Equal(expected, editor.Find("[data-testid=calculated-value-expression-result]").TextContent.Trim());
    }

    [Fact]
    public void WhenANewValueHasARelativePath_ThenTheEditorShowsNoResultAsThePathHasNoPageYet()
    {
        // Act
        var editor = RenderEditor(CreateValue("meter/Power"), isCreating: true);

        // Assert
        Assert.Empty(editor.FindAll("[data-testid=calculated-value-expression-result]"));
        Assert.True(editor.Instance.IsValid);
    }

    [Fact]
    public void WhenACellOfATableShowsAValue_ThenItIsCalculated()
    {
        // Arrange
        var card = new Card(InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry());
        var resolver = new SubjectPathResolver(((IInterceptorSubject)card).Context, () => card);
        card.Content = new CalculatedValue(resolver, _authorization) { Expression = "20 + 1", Unit = StateUnit.Watt };

        // Act
        var reading = ValueReader.ReadProperty(resolver, card.Content, nameof(CalculatedValue.Value), valueMap: null, timeZone: null, FixedPermissions.Unrestricted);

        // Assert
        Assert.Equal("21 W", reading.Text);
    }

    [Theory]
    [InlineData("solar/Value")]
    [InlineData("/Content/Value")]
    public void WhenThePathOfAValueIsTypedForAPage_ThenThePickerPreviewsIt(string path)
    {
        // Arrange
        using var graph = new PersistenceTestGraph();
        var card = CreateCardWithValue(graph);

        // Act
        var picker = _context.Render<SubjectPathPicker>(parameters => parameters
            .Add(component => component.Value, path)
            .Add(component => component.LocalSubjects, new Dictionary<string, IInterceptorSubject> { ["solar"] = card.Content! }));

        // Assert
        Assert.Contains("Preview: 21", picker.Markup);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhenTheTreeIsExpanded_ThenThePickerOffersAValueThatIsNotPublishedOnlyForAPage(bool isForPage)
    {
        // Arrange
        using var graph = new PersistenceTestGraph();
        CreateCardWithValue(graph);
        graph.RootManager.Root = new PartlyPublishedSubject(graph.Context);
        var picker = _context.Render<SubjectPathPicker>(parameters => parameters
            .Add(component => component.LocalSubjects, isForPage ? new Dictionary<string, IInterceptorSubject>() : null));

        // Act
        await picker.Find(".mud-treeview-item-arrow button").ClickAsync(new MouseEventArgs());

        // Assert
        Assert.Contains(nameof(PartlyPublishedSubject.Power), picker.Markup);
        Assert.Equal(isForPage, picker.Markup.Contains(nameof(PartlyPublishedSubject.Unpublished)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhenASubjectHasOnlyAValueThatIsNotPublished_ThenItCanBeExpandedOnlyForAPage(bool isForPage)
    {
        // Arrange
        using var graph = new PersistenceTestGraph();
        var card = CreateCardWithValue(graph);
        graph.RootManager.Root = card.Content;

        // Act
        var picker = _context.Render<SubjectPathPicker>(parameters => parameters
            .Add(component => component.LocalSubjects, isForPage ? new Dictionary<string, IInterceptorSubject>() : null));

        // Assert
        Assert.Equal(isForPage ? 1 : 0, picker.FindAll(".mud-treeview-item-arrow button").Count);
    }

    // Creates a card with the value 21 as the root of the paths, and registers what the path picker needs.
    private Card CreateCardWithValue(PersistenceTestGraph graph)
    {
        var card = new Card(InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry());
        var resolver = new SubjectPathResolver(((IInterceptorSubject)card).Context, () => card);
        card.Content = new CalculatedValue(resolver, _authorization) { Expression = "20 + 1" };
        _context.Services.AddSingleton(resolver);
        _context.Services.AddSingleton(graph.RootManager);
        _context.Render<MudPopoverProvider>();
        return card;
    }

    [Fact]
    public async Task WhenTheEditedExpressionUsesTheValueItself_ThenTheEditorShowsTheCircleAndCanSave()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry();
        var card = new Card(context);
        using var authorization = new AuthorizationService(context, () => card);
        var value = new CalculatedValue(new SubjectPathResolver(context, () => card), authorization) { Expression = "1 + 1" };
        card.Content = value;
        var editor = RenderEditor(value);

        // Act
        await editor.Find(FieldText).InputAsync("/Content/Value + 1");

        // Assert
        Assert.Equal(
            "circular: /Content -> /Content",
            editor.Find("[data-testid=calculated-value-expression-error]").TextContent.Trim());
        Assert.True(editor.Instance.IsValid);
        Assert.Null(value.GetError());
    }

    [Fact]
    public async Task WhenTheExpressionHasAMistakeAndIsSaved_ThenTheValueKeepsItsExpressionAndTheEditorStaysDirty()
    {
        // Arrange
        var value = CreateValue("1 + 1");
        var editor = RenderEditor(value);

        // Act
        await editor.Find(FieldText).InputAsync("1 +");
        await editor.InvokeAsync(() => editor.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.Equal("1 + 1", value.Expression);
        Assert.True(editor.Instance.IsDirty);
    }

    [Fact]
    public async Task WhenAnEditIsSaved_ThenTheHostIsToldThatNothingIsLeftToSave()
    {
        // Arrange
        var editor = RenderEditor(CreateValue("1 + 1"));
        var isDirtyChanges = new List<bool>();
        editor.Instance.IsDirtyChanged += isDirtyChanges.Add;

        // Act
        await editor.Find(FieldText).InputAsync("2 * 4");
        await editor.InvokeAsync(() => editor.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.Equal([true, false], isDirtyChanges);
    }
}
