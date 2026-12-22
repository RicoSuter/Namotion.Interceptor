using Bunit;
using HomeBlaze.Components.Abstractions.TimeZones;
using HomeBlaze.Components.Inputs;
using HomeBlaze.Services;
using HomeBlaze.Virtual.Model;
using HomeBlaze.Virtual.Runtime;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MudBlazor;
using MudBlazor.Services;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Virtual.Blazor.Tests;

// Owns the context instead of deriving from it: the popover services of MudBlazor can only be disposed asynchronously,
// and xUnit disposes a test class synchronously.
public class VirtualSubjectEditComponentTests : IAsyncLifetime
{
    private readonly BunitContext _context = new();
    private readonly VirtualSubject _subject;
    private readonly IRenderedComponent<MudPopoverProvider> _popovers;

    public VirtualSubjectEditComponentTests()
    {
        _context.JSInterop.Mode = JSRuntimeMode.Loose;
        _context.Services.AddMudServices();
        _context.Services.AddSingleton(TimeProvider.System);
        _context.Services.AddScoped<PreviewTicker>();
        _context.Services.AddScoped<ITimeZoneDisplay, TimeZoneDisplayService>();
        var resolver = new SubjectPathResolver(InterceptorSubjectContext.Create(), () => null);
        _context.Services.AddSingleton(resolver);
        _subject = new VirtualSubject(resolver, NullLogger<VirtualSubject>.Instance);
        _popovers = _context.Render<MudPopoverProvider>();
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync() => _context.DisposeAsync().AsTask();

    private static Task ShowTabAsync(IRenderedComponent<VirtualSubjectEditComponent> editor, string tab) =>
        editor.Find($"[data-testid=virtual-tab-{tab}]").ClickAsync();

    private static void ShowTab(IRenderedComponent<VirtualSubjectEditComponent> editor, string tab) =>
        editor.Find($"[data-testid=virtual-tab-{tab}]").Click();

    // Opens the list of problems in the row of the tabs and gets its entries.
    private async Task<IReadOnlyList<AngleSharp.Dom.IElement>> OpenProblemsAsync(IRenderedComponent<VirtualSubjectEditComponent> editor)
    {
        await editor.Find("[data-testid=virtual-problems] button").ClickAsync();
        return _popovers.FindAll("[data-testid=virtual-errors] .mud-menu-item");
    }

    [Fact]
    public void WhenAPropertyIsAdded_ThenTheEditorIsInvalidUntilItsExpressionIsWritten()
    {
        // Arrange
        var editor = _context.Render<VirtualSubjectEditComponent>(parameters => parameters.Add(component => component.Subject, _subject));

        // Act
        ShowTab(editor, "properties");
        editor.Find("[data-testid=virtual-add-property]").Click();
        var isValidWithoutExpression = editor.Instance.IsValid;
        editor.Find("[data-testid=virtual-expression-text]").Input("1 + 1");

        // Assert
        Assert.False(isValidWithoutExpression);
        Assert.True(editor.Instance.IsValid);
    }

    [Fact]
    public async Task WhenTheIssueOfAnEntryIsFixed_ThenTheProblemsAndTheMarkOfTheTabAreGone()
    {
        // Arrange
        var editor = _context.Render<VirtualSubjectEditComponent>(parameters => parameters.Add(component => component.Subject, _subject));
        await ShowTabAsync(editor, "properties");
        await editor.Find("[data-testid=virtual-add-property]").ClickAsync();
        var problems = editor.Find("[data-testid=virtual-problems] button").GetAttribute("aria-label");
        var tab = editor.Find("[data-testid=virtual-tab-properties]");
        var isTabMarked = tab.QuerySelectorAll(".mud-badge-dot").Length == 1 && tab.GetAttribute("aria-description") == "Has problems";

        // Act
        await editor.Find("[data-testid=virtual-expression-text]").InputAsync("1 + 1");

        // Assert
        Assert.Equal("1 problem", problems);
        Assert.True(isTabMarked);
        Assert.Empty(editor.FindAll("[data-testid=virtual-problems]"));
        Assert.Empty(editor.FindAll("[data-testid=virtual-tab-properties] .mud-badge-dot"));
        Assert.Null(editor.Find("[data-testid=virtual-tab-properties]").GetAttribute("aria-description"));
    }

    [Fact]
    public async Task WhenTheEditorIsSaved_ThenTheSubjectHasTheEntries()
    {
        // Arrange
        var editor = _context.Render<VirtualSubjectEditComponent>(parameters => parameters.Add(component => component.Subject, _subject));
        await ShowTabAsync(editor, "properties");
        await editor.Find("[data-testid=virtual-add-property]").ClickAsync();
        await editor.Find("[data-testid=virtual-expression-text]").InputAsync("1 + 1");

        // Act
        await editor.InvokeAsync(() => editor.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.Equal("1 + 1", _subject.Properties!["Property"].Expression);
        Assert.False(editor.Instance.IsDirty);
    }

    [Fact]
    public async Task WhenTheEditorIsSavedWithErrors_ThenItThrowsAndTheSubjectIsUnchanged()
    {
        // Arrange
        var properties = new Dictionary<string, VirtualProperty> { ["A"] = new() { Expression = "1", DataType = VirtualDataType.Number } };
        _subject.Properties = properties;
        var editor = _context.Render<VirtualSubjectEditComponent>(parameters => parameters.Add(component => component.Subject, _subject));
        await ShowTabAsync(editor, "properties");
        await editor.Find("[data-testid=virtual-add-property]").ClickAsync();

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() => editor.InvokeAsync(() => editor.Instance.SaveAsync(CancellationToken.None)));
        Assert.Same(properties, _subject.Properties);
        Assert.True(editor.Instance.IsDirty);
    }

    [Fact]
    public async Task WhenABindingIsSelected_ThenItsPathPickerOffersTheTargetsABindingCanWrite()
    {
        // Arrange
        _subject.Properties = new Dictionary<string, VirtualProperty>
        {
            ["Target"] = new() { Path = "/Meter/Power", DataType = VirtualDataType.Number }
        };
        var editor = _context.Render<VirtualSubjectEditComponent>(parameters => parameters.Add(component => component.Subject, _subject));

        // Act
        await ShowTabAsync(editor, "properties");
        await editor.Find("[data-testid=virtual-entry-Target] > .mud-treeview-item-content").ClickAsync();

        // Assert
        Assert.Equal<Func<RegisteredSubjectProperty, bool>?>(VirtualExpression.CanBind, editor.FindComponent<SubjectPathField>().Instance.CanSelectProperty);
    }

    [Fact]
    public async Task WhenAnEntryIsAddedToACollapsedSubject_ThenTheSubjectIsExpanded()
    {
        // Arrange
        _subject.Properties = new Dictionary<string, VirtualProperty>
        {
            ["Group"] = new() { Properties = new Dictionary<string, VirtualProperty> { ["A"] = new() { Expression = "1", DataType = VirtualDataType.Number } } }
        };
        var editor = _context.Render<VirtualSubjectEditComponent>(parameters => parameters.Add(component => component.Subject, _subject));
        await ShowTabAsync(editor, "properties");
        await editor.Find("[data-testid=virtual-entry-Group] > .mud-treeview-item-content").ClickAsync();
        await editor.Find("[data-testid=virtual-entry-Group] .mud-treeview-item-arrow button").ClickAsync();
        var isCollapsed = !editor.Find("[data-testid=virtual-entry-Group] .mud-treeview-item-arrow button").ClassList.Contains("mud-transform");

        // Act
        await editor.Find("[data-testid=virtual-add-property]").ClickAsync();

        // Assert
        Assert.True(isCollapsed);
        Assert.Contains("mud-transform", editor.Find("[data-testid=virtual-entry-Group] .mud-treeview-item-arrow button").ClassList);
        Assert.Contains("mud-treeview-item-selected", editor.Find("[data-testid='virtual-entry-Group/Property'] > .mud-treeview-item-content").ClassList);
    }

    [Fact]
    public async Task WhenTheRootIsSelected_ThenAPropertyIsAddedAtTheRoot()
    {
        // Arrange
        _subject.Properties = new Dictionary<string, VirtualProperty>
        {
            ["Group"] = new() { Properties = new Dictionary<string, VirtualProperty> { ["A"] = new() { Expression = "1", DataType = VirtualDataType.Number } } }
        };
        var editor = _context.Render<VirtualSubjectEditComponent>(parameters => parameters.Add(component => component.Subject, _subject));
        await ShowTabAsync(editor, "properties");
        await editor.Find("[data-testid='virtual-entry-Group/A'] > .mud-treeview-item-content").ClickAsync();

        // Act
        await editor.Find("[data-testid=virtual-entry-root] > .mud-treeview-item-content").ClickAsync();
        await editor.Find("[data-testid=virtual-add-property]").ClickAsync();

        // Assert
        Assert.Contains("mud-treeview-item-selected", editor.Find("[data-testid=virtual-entry-Property] > .mud-treeview-item-content").ClassList);
        Assert.Empty(editor.FindAll("[data-testid='virtual-entry-Group/Property']"));
    }

    [Fact]
    public async Task WhenTheSelectionChanges_ThenTheAddTargetNamesTheRootOrTheSubjectThatHoldsIt()
    {
        // Arrange
        _subject.Title = "Pump overview";
        _subject.Properties = new Dictionary<string, VirtualProperty>
        {
            ["Group"] = new() { Properties = new Dictionary<string, VirtualProperty> { ["A"] = new() { Expression = "1", DataType = VirtualDataType.Number } } }
        };
        var editor = _context.Render<VirtualSubjectEditComponent>(parameters => parameters.Add(component => component.Subject, _subject));
        await ShowTabAsync(editor, "properties");
        var initialTarget = editor.Find("[data-testid=virtual-add-target]").TextContent;
        var isRootSelectedInitially = editor.Find("[data-testid=virtual-entry-root] > .mud-treeview-item-content").ClassList.Contains("mud-treeview-item-selected");

        // Act
        await editor.Find("[data-testid='virtual-entry-Group/A'] > .mud-treeview-item-content").ClickAsync();

        // Assert
        Assert.True(isRootSelectedInitially);
        Assert.Equal("New entries go into Pump overview", initialTarget);
        Assert.Equal("New entries go into Group", editor.Find("[data-testid=virtual-add-target]").TextContent);
    }

    [Fact]
    public async Task WhenATopLevelEntryIsDeleted_ThenTheRootIsSelected()
    {
        // Arrange
        _subject.Properties = new Dictionary<string, VirtualProperty> { ["A"] = new() { Expression = "1", DataType = VirtualDataType.Number } };
        var editor = _context.Render<VirtualSubjectEditComponent>(parameters => parameters.Add(component => component.Subject, _subject));
        await ShowTabAsync(editor, "properties");
        await editor.Find("[data-testid=virtual-entry-A] > .mud-treeview-item-content").ClickAsync();

        // Act
        await editor.Find("[data-testid=virtual-delete]").ClickAsync();

        // Assert
        Assert.Contains("mud-treeview-item-selected", editor.Find("[data-testid=virtual-entry-root] > .mud-treeview-item-content").ClassList);
        Assert.Contains("become properties of the subject", editor.Find("[data-testid=virtual-root-detail]").TextContent);
    }

    [Fact]
    public async Task WhenEntriesReadEachOther_ThenTheEditorReportsItAndIsInvalid()
    {
        // Arrange
        _subject.Properties = new Dictionary<string, VirtualProperty>
        {
            ["A"] = new() { Expression = "B", DataType = VirtualDataType.Number },
            ["B"] = new() { Expression = "A", DataType = VirtualDataType.Number }
        };

        // Act
        var editor = _context.Render<VirtualSubjectEditComponent>(parameters => parameters.Add(component => component.Subject, _subject));

        // Assert
        Assert.False(editor.Instance.IsValid);
        Assert.Contains((await OpenProblemsAsync(editor)).Select(problem => problem.TextContent), text => text.Contains("reads itself"));
    }

    [Fact]
    public async Task WhenAnIssueOfAnEntryIsClicked_ThenThePropertiesTabIsMarkedAndShowsTheEntry()
    {
        // Arrange
        _subject.Properties = new Dictionary<string, VirtualProperty>
        {
            ["A"] = new() { Expression = "B", DataType = VirtualDataType.Number },
            ["B"] = new() { Expression = "A", DataType = VirtualDataType.Number }
        };
        var editor = _context.Render<VirtualSubjectEditComponent>(parameters => parameters.Add(component => component.Subject, _subject));
        var isPropertiesTabMarked = editor.FindAll("[data-testid=virtual-tab-properties] .mud-badge-dot").Count == 1;
        var isGeneralTabMarked = editor.FindAll("[data-testid=virtual-tab-general] .mud-badge-dot").Count == 1;

        // Act
        await (await OpenProblemsAsync(editor)).First(problem => problem.TextContent.StartsWith("B:")).ClickAsync();

        // Assert
        Assert.True(isPropertiesTabMarked);
        Assert.False(isGeneralTabMarked);
        Assert.Equal("B", editor.Find("[data-testid=virtual-name]").GetAttribute("value"));
    }

    [Fact]
    public async Task WhenAPropertyIsSelected_ThenJsonIsNotOffered()
    {
        // Arrange
        _subject.Properties = new Dictionary<string, VirtualProperty> { ["A"] = new() { Expression = "1", DataType = VirtualDataType.Number } };
        var editor = _context.Render<VirtualSubjectEditComponent>(parameters => parameters.Add(component => component.Subject, _subject));

        // Act
        await ShowTabAsync(editor, "properties");
        await editor.Find("[data-testid=virtual-entry-A] > .mud-treeview-item-content").ClickAsync();

        // Assert
        Assert.NotEmpty(editor.FindAll("[data-testid=virtual-source]"));
        Assert.Empty(editor.FindAll("[data-testid=virtual-source-json]"));
    }

    [Fact]
    public async Task WhenAnEntryReadsJson_ThenItIsShownWithItsIssueAndKeptAsItIs()
    {
        // Arrange
        var json = new VirtualProperty { Json = "$.power", Source = "meter", DataType = VirtualDataType.Number };
        var properties = new Dictionary<string, VirtualProperty> { ["Power"] = json };
        _subject.Properties = properties;
        var editor = _context.Render<VirtualSubjectEditComponent>(parameters => parameters.Add(component => component.Subject, _subject));

        // Act
        await ShowTabAsync(editor, "properties");
        await editor.Find("[data-testid=virtual-entry-Power] > .mud-treeview-item-content").ClickAsync();
        await ShowTabAsync(editor, "general");
        await editor.Find("[data-testid=virtual-title]").InputAsync("Meter");

        // Assert
        Assert.False(editor.Instance.IsValid);
        Assert.Contains((await OpenProblemsAsync(editor)).Select(problem => problem.TextContent), text => text.EndsWith("A virtual subject cannot read JSON; use an HTTP subject."));
        await Assert.ThrowsAsync<InvalidOperationException>(() => editor.InvokeAsync(() => editor.Instance.SaveAsync(CancellationToken.None)));
        Assert.Same(properties, _subject.Properties);
    }

    [Fact]
    public void WhenTheVirtualSubjectEditorIsShown_ThenItOffersNoDictionary()
    {
        // Act
        var editor = _context.Render<VirtualSubjectEditComponent>(parameters => parameters.Add(component => component.Subject, _subject));

        // Assert
        ShowTab(editor, "properties");
        Assert.NotEmpty(editor.FindAll("[data-testid=virtual-add-property]"));
        Assert.Empty(editor.FindAll("[data-testid=virtual-add-dictionary]"));
    }
}
