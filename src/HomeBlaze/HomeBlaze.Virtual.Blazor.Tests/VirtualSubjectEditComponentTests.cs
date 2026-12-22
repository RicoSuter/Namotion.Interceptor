using Bunit;
using HomeBlaze.Components.Inputs;
using HomeBlaze.Virtual.Model;
using HomeBlaze.Virtual.Runtime;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Virtual.Blazor.Tests;

public class VirtualSubjectEditComponentTests : IAsyncLifetime
{
    private readonly EditorTestContext _context = new();
    private readonly VirtualSubject _subject;

    public VirtualSubjectEditComponentTests()
    {
        _subject = new VirtualSubject(_context.Resolver, NullLogger<VirtualSubject>.Instance);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync() => _context.DisposeAsync().AsTask();

    private IRenderedComponent<VirtualSubjectEditComponent> Render() => _context.Render<VirtualSubjectEditComponent>(_subject);

    [Fact]
    public async Task WhenAPropertyIsAdded_ThenTheEditorIsInvalidUntilItsExpressionIsWritten()
    {
        // Arrange
        var editor = Render();

        // Act
        await editor.ShowTabAsync("properties");
        await editor.Find("[data-testid=virtual-add-property]").ClickAsync();
        var isValidWithoutExpression = editor.Instance.IsValid;
        await editor.Find("[data-testid=virtual-expression-text]").InputAsync("1 + 1");

        // Assert
        Assert.False(isValidWithoutExpression);
        Assert.True(editor.Instance.IsValid);
    }

    [Fact]
    public async Task WhenTheIssueOfAnEntryIsFixed_ThenTheProblemsAndTheMarkOfTheTabAreGone()
    {
        // Arrange
        var editor = Render();
        await editor.ShowTabAsync("properties");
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
        var editor = Render();
        await editor.ShowTabAsync("properties");
        await editor.Find("[data-testid=virtual-add-property]").ClickAsync();
        await editor.Find("[data-testid=virtual-expression-text]").InputAsync("1 + 1");

        // Act
        await editor.SaveAsync();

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
        var editor = Render();
        await editor.ShowTabAsync("properties");
        await editor.Find("[data-testid=virtual-add-property]").ClickAsync();

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() => editor.SaveAsync());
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
        var editor = Render();

        // Act
        await editor.ShowTabAsync("properties");
        await editor.SelectEntryAsync("Target");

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
        var editor = Render();
        await editor.ShowTabAsync("properties");
        await editor.SelectEntryAsync("Group");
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
    public async Task WhenAnIssueOfAnEntryInACollapsedSubjectIsClicked_ThenTheSubjectIsExpandedAndTheEntrySelected()
    {
        // Arrange
        _subject.Properties = new Dictionary<string, VirtualProperty>
        {
            ["Group"] = new() { Properties = new Dictionary<string, VirtualProperty> { ["A"] = new() { Expression = "1 +", DataType = VirtualDataType.Number } } }
        };
        var editor = Render();
        await editor.ShowTabAsync("properties");
        await editor.Find("[data-testid=virtual-entry-Group] .mud-treeview-item-arrow button").ClickAsync();
        var isCollapsed = !editor.Find("[data-testid=virtual-entry-Group] .mud-treeview-item-arrow button").ClassList.Contains("mud-transform");
        var problem = (await _context.OpenProblemsAsync(editor)).Single(element => element.TextContent.StartsWith("Group/A:"));

        // Act
        await problem.ClickAsync();

        // Assert
        Assert.True(isCollapsed);
        Assert.Contains("mud-transform", editor.Find("[data-testid=virtual-entry-Group] .mud-treeview-item-arrow button").ClassList);
        Assert.Contains("mud-treeview-item-selected", editor.Find("[data-testid='virtual-entry-Group/A'] > .mud-treeview-item-content").ClassList);
    }

    [Fact]
    public async Task WhenTheRootIsSelected_ThenAPropertyIsAddedAtTheRoot()
    {
        // Arrange
        _subject.Properties = new Dictionary<string, VirtualProperty>
        {
            ["Group"] = new() { Properties = new Dictionary<string, VirtualProperty> { ["A"] = new() { Expression = "1", DataType = VirtualDataType.Number } } }
        };
        var editor = Render();
        await editor.ShowTabAsync("properties");
        await editor.SelectEntryAsync("Group/A");

        // Act
        await editor.SelectEntryAsync("root");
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
        var editor = Render();
        await editor.ShowTabAsync("properties");
        var initialTarget = editor.Find("[data-testid=virtual-add-target]").TextContent;
        var isRootSelectedInitially = editor.Find("[data-testid=virtual-entry-root] > .mud-treeview-item-content").ClassList.Contains("mud-treeview-item-selected");

        // Act
        await editor.SelectEntryAsync("Group/A");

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
        var editor = Render();
        await editor.ShowTabAsync("properties");
        await editor.SelectEntryAsync("A");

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
        var editor = Render();

        // Assert
        Assert.False(editor.Instance.IsValid);
        Assert.Contains((await _context.OpenProblemsAsync(editor)).Select(problem => problem.TextContent), text => text.Contains("reads itself"));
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
        var editor = Render();
        var isPropertiesTabMarked = editor.FindAll("[data-testid=virtual-tab-properties] .mud-badge-dot").Count == 1;

        // Act
        await (await _context.OpenProblemsAsync(editor)).First(problem => problem.TextContent.StartsWith("B:")).ClickAsync();

        // Assert
        Assert.True(isPropertiesTabMarked);
        Assert.Equal("B", editor.Find("[data-testid=virtual-name]").GetAttribute("value"));
    }

    [Fact]
    public async Task WhenAPropertyIsSelected_ThenNeitherJsonNorDictionaryIsOffered()
    {
        // Arrange
        _subject.Properties = new Dictionary<string, VirtualProperty> { ["A"] = new() { Expression = "1", DataType = VirtualDataType.Number } };
        var editor = Render();

        // Act
        await editor.ShowTabAsync("properties");
        await editor.SelectEntryAsync("A");

        // Assert
        Assert.NotEmpty(editor.FindAll("[data-testid=virtual-source]"));
        Assert.Empty(editor.FindAll("[data-testid=virtual-source-json]"));
        Assert.NotEmpty(editor.FindAll("[data-testid=virtual-add-property]"));
        Assert.Empty(editor.FindAll("[data-testid=virtual-add-dictionary]"));
    }

    [Fact]
    public async Task WhenAnEntryReadsJson_ThenItIsShownWithItsIssueAndKeptAsItIs()
    {
        // Arrange
        var json = new VirtualProperty { Json = "$.power", Source = "meter", DataType = VirtualDataType.Number };
        var properties = new Dictionary<string, VirtualProperty> { ["Power"] = json };
        _subject.Properties = properties;
        var editor = Render();

        // Act
        await editor.ShowTabAsync("properties");
        await editor.SelectEntryAsync("Power");
        await editor.ShowTabAsync("general");
        await editor.Find("[data-testid=virtual-title]").InputAsync("Meter");

        // Assert
        Assert.False(editor.Instance.IsValid);
        Assert.Contains((await _context.OpenProblemsAsync(editor)).Select(problem => problem.TextContent), text => text.EndsWith("A virtual subject cannot read JSON; use an HTTP subject."));
        await Assert.ThrowsAsync<InvalidOperationException>(() => editor.SaveAsync());
        Assert.Same(properties, _subject.Properties);
    }
}
