using Bunit;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Components.Abstractions.TimeZones;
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
        // Click() and Input() do not wait: they only queue the event while the preview tick of the editor occupies the renderer.
        await editor.Find("[data-testid=virtual-add-property]").ClickAsync();
        var isValidWithoutExpression = editor.Instance.IsValid;
        await editor.Find("[data-testid=virtual-expression-text]").InputAsync("1 + 1");

        // Assert
        Assert.False(isValidWithoutExpression);
        Assert.True(editor.Instance.IsValid);
    }

    [Fact]
    public async Task WhenTheIssueOfAnEntryIsFixed_ThenTheProblemsTheCountOfTheTabAndTheErrorOfTheFieldAreGone()
    {
        // Arrange
        var editor = Render();
        await editor.ShowTabAsync("properties");
        await editor.Find("[data-testid=virtual-add-property]").ClickAsync();
        var problems = editor.Find("[data-testid=virtual-problems] button").GetAttribute("aria-label");
        var tabProblems = editor.GetTabProblems("properties");
        var error = editor.Find("[data-testid=virtual-expression-error]").TextContent.Trim();

        // Act
        await editor.Find("[data-testid=virtual-expression-text]").InputAsync("1 + 1");

        // Assert
        Assert.Equal("1 problem", problems);
        Assert.Equal(("1", "Properties, 1 problem"), tabProblems);
        Assert.Equal("An expression is required.", error);
        Assert.Empty(editor.FindAll("[data-testid=virtual-problems]"));
        Assert.Equal(((string?)null, (string?)null), editor.GetTabProblems("properties"));
        Assert.Empty(editor.FindAll("[data-testid=virtual-expression-error]"));
    }

    [Fact]
    public async Task WhenANameIsNoIdentifier_ThenTheNameFieldShowsTheIssueAndTheDetailsShowNoBox()
    {
        // Arrange
        var editor = Render();
        await editor.ShowTabAsync("properties");
        await editor.Find("[data-testid=virtual-add-property]").ClickAsync();
        await editor.Find("[data-testid=virtual-expression-text]").InputAsync("1");

        // Act
        await editor.Find("[data-testid=virtual-name]").InputAsync("1st");

        // Assert
        Assert.Equal("A name has letters, digits and underscores only and does not start with a digit.", editor.GetFieldError("virtual-name"));
        Assert.Empty(editor.FindAll("[data-testid=virtual-expression-error]"));
        Assert.Empty(editor.FindAll(".virtual-detail-column .mud-alert"));
    }

    [Fact]
    public async Task WhenTwoEntriesShareAName_ThenTheNameFieldShowsTheIssue()
    {
        // Arrange
        _subject.Properties = new Dictionary<string, VirtualProperty>
        {
            ["A"] = new() { Expression = "1", DataType = VirtualDataType.Number },
            ["B"] = new() { Expression = "2", DataType = VirtualDataType.Number }
        };
        var editor = Render();
        await editor.ShowTabAsync("properties");
        await editor.SelectEntryAsync("B");

        // Act
        await editor.Find("[data-testid=virtual-name]").InputAsync("A");

        // Assert
        Assert.Equal("The name is used twice at this level.", editor.GetFieldError("virtual-name"));
    }

    [Fact]
    public async Task WhenABindingHasNoPath_ThenThePathFieldShowsTheIssue()
    {
        // Arrange
        _subject.Properties = new Dictionary<string, VirtualProperty> { ["Target"] = new() { Path = "", DataType = VirtualDataType.Number } };
        var editor = Render();
        await editor.ShowTabAsync("properties");

        // Act
        await editor.SelectEntryAsync("Target");

        // Assert
        Assert.Equal("A path is required.", editor.GetFieldError("subject-path-field"));
        Assert.Null(editor.GetFieldError("virtual-name"));
    }

    [Fact]
    public async Task WhenAnEntryHasNoDataType_ThenTheDataTypeFieldShowsTheIssue()
    {
        // Arrange
        _subject.Properties = new Dictionary<string, VirtualProperty> { ["A"] = new() { Expression = "1" } };
        var editor = Render();
        await editor.ShowTabAsync("properties");

        // Act
        await editor.SelectEntryAsync("A");

        // Assert
        Assert.Equal("A data type is required.", editor.GetFieldError("virtual-data-type"));
        Assert.Empty(editor.FindAll("[data-testid=virtual-expression-error]"));
    }

    [Fact]
    public async Task WhenAnEntryReadsItself_ThenItsExpressionFieldShowsTheIssue()
    {
        // Arrange
        _subject.Properties = new Dictionary<string, VirtualProperty> { ["A"] = new() { Expression = "A + 1", DataType = VirtualDataType.Number } };
        var editor = Render();
        await editor.ShowTabAsync("properties");

        // Act
        await editor.SelectEntryAsync("A");

        // Assert
        Assert.Equal("The entry reads itself through other entries.", editor.Find("[data-testid=virtual-expression-error]").TextContent.Trim());
    }

    [Fact]
    public async Task WhenAnEntryReadsJson_ThenTheKindShowsTheIssue()
    {
        // Arrange
        _subject.Properties = new Dictionary<string, VirtualProperty>
        {
            ["Power"] = new() { Json = "$.power", Source = "meter", DataType = VirtualDataType.Number }
        };
        var editor = Render();
        await editor.ShowTabAsync("properties");

        // Act
        await editor.SelectEntryAsync("Power");

        // Assert
        var kindError = editor.Find("[data-testid=virtual-kind-error]");
        Assert.Equal("A virtual subject cannot read JSON; use an HTTP subject.", kindError.TextContent.Trim());
        var kind = editor.Find("[data-testid=virtual-source]");
        Assert.Equal("Kind", kind.GetAttribute("aria-label"));
        Assert.Equal(kindError.Id, kind.GetAttribute("aria-describedby"));
        Assert.Null(editor.GetFieldError("virtual-name"));
    }

    [Fact]
    public async Task WhenAnIssueIsAboutAFieldTheEntryDoesNotShow_ThenTheNameFieldShowsIt()
    {
        // Arrange
        _subject.Properties = new Dictionary<string, VirtualProperty>
        {
            ["Channels"] = new()
            {
                Json = "$.channels[*]", Source = "meter", Key = "$.id",
                Items = new Dictionary<string, VirtualProperty> { ["Snr"] = new() { Json = "$.snr", DataType = VirtualDataType.Number } }
            }
        };
        var editor = Render();
        await editor.ShowTabAsync("properties");

        // Act
        await editor.SelectEntryAsync("Channels");

        // Assert
        Assert.Equal("A virtual subject cannot have dictionaries; use an HTTP subject.", editor.GetFieldError("virtual-name"));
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
    public async Task WhenAnIssueOfAnEntryIsClicked_ThenThePropertiesTabHasTheCountAndShowsTheEntry()
    {
        // Arrange
        _subject.Properties = new Dictionary<string, VirtualProperty>
        {
            ["A"] = new() { Expression = "B", DataType = VirtualDataType.Number },
            ["B"] = new() { Expression = "A", DataType = VirtualDataType.Number }
        };
        var editor = Render();
        var propertiesTabProblems = editor.GetTabProblems("properties");

        // Act
        await (await _context.OpenProblemsAsync(editor)).First(problem => problem.TextContent.StartsWith("B:")).ClickAsync();

        // Assert
        Assert.Equal(("2", "Properties, 2 problems"), propertiesTabProblems);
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

    [Theory]
    [InlineData("Power", "Power", "Property")]
    [InlineData("Power@Minimum", "Minimum", "Attribute of Power")]
    [InlineData("Internet", "Internet", "Nested subject")]
    [InlineData("Internet/Locked", "Locked", "Property in Internet")]
    [InlineData("Internet/Weather", "Weather", "Nested subject in Internet")]
    [InlineData("Internet/Weather/Rain@Maximum", "Maximum", "Attribute of Rain")]
    public async Task WhenAnEntryIsSelected_ThenTheHeaderShowsItsNameAndWhatItIsAndWhereItSits(string path, string title, string kind)
    {
        // Arrange
        static VirtualProperty Number(IReadOnlyDictionary<string, VirtualProperty>? attributes = null) =>
            new() { Expression = "1", DataType = VirtualDataType.Number, Attributes = attributes };

        _subject.Properties = new Dictionary<string, VirtualProperty>
        {
            ["Power"] = Number(new Dictionary<string, VirtualProperty> { ["Minimum"] = Number() }),
            ["Internet"] = new()
            {
                Properties = new Dictionary<string, VirtualProperty>
                {
                    ["Locked"] = Number(),
                    ["Weather"] = new()
                    {
                        Properties = new Dictionary<string, VirtualProperty> { ["Rain"] = Number(new Dictionary<string, VirtualProperty> { ["Maximum"] = Number() }) }
                    }
                }
            }
        };
        var editor = Render();
        await editor.ShowTabAsync("properties");

        // Act
        await editor.SelectEntryAsync(path);

        // Assert
        Assert.Equal(title, editor.Find("[data-testid=virtual-detail-title]").TextContent);
        Assert.Equal(kind, editor.Find("[data-testid=virtual-detail-kind]").TextContent);
        Assert.NotNull(editor.Find("[data-testid=virtual-detail-header] [data-testid=virtual-delete]"));
    }

    [Theory]
    [InlineData(null, "Subject")]
    [InlineData("Pump overview", "Pump overview")]
    public async Task WhenTheRootIsSelected_ThenTheHeaderShowsTheTitleOfTheSubjectAndNoDelete(string? subjectTitle, string title)
    {
        // Arrange
        _subject.Title = subjectTitle;
        var editor = Render();

        // Act
        await editor.ShowTabAsync("properties");

        // Assert
        Assert.Equal(title, editor.Find("[data-testid=virtual-detail-title]").TextContent);
        Assert.Equal("Virtual subject", editor.Find("[data-testid=virtual-detail-kind]").TextContent);
        Assert.Empty(editor.FindAll("[data-testid=virtual-delete]"));
    }

    [Fact]
    public async Task WhenTheNameIsTyped_ThenTheHeaderFollowsIt()
    {
        // Arrange
        var editor = Render();
        await editor.ShowTabAsync("properties");
        await editor.Find("[data-testid=virtual-add-property]").ClickAsync();
        var initialTitle = editor.Find("[data-testid=virtual-detail-title]").TextContent;

        // Act
        await editor.Find("[data-testid=virtual-name]").InputAsync("Pressure");
        var typedTitle = editor.Find("[data-testid=virtual-detail-title]").TextContent;
        await editor.Find("[data-testid=virtual-name]").InputAsync("");

        // Assert
        Assert.Equal("Property", initialTitle);
        Assert.Equal("Pressure", typedTitle);
        Assert.Equal("(no name)", editor.Find("[data-testid=virtual-detail-title]").TextContent);
    }

    [Fact]
    public async Task WhenIntegralIsChosen_ThenTheEntryKeepsItsExpressionAndBecomesACumulativeNumber()
    {
        // Arrange
        _subject.Properties = new Dictionary<string, VirtualProperty> { ["Energy"] = new() { Expression = "/Meter/Power", DataType = VirtualDataType.Text } };
        var editor = Render();
        await editor.ShowTabAsync("properties");
        await editor.SelectEntryAsync("Energy");

        // Act
        await editor.Find("[data-testid=virtual-source-integral]").ClickAsync();
        await editor.SaveAsync();

        // Assert
        var expected = new VirtualProperty
        {
            Integral = "/Meter/Power",
            DataType = VirtualDataType.Number,
            State = new VirtualState { Unit = StateUnit.WattHour, IsCumulative = true }
        };
        Assert.Equal(expected, _subject.Properties["Energy"]);
    }

    [Fact]
    public async Task WhenAnAttributeIsSelected_ThenIntegralIsNotOffered()
    {
        // Arrange
        _subject.Properties = new Dictionary<string, VirtualProperty>
        {
            ["A"] = new()
            {
                Expression = "1",
                DataType = VirtualDataType.Number,
                Attributes = new Dictionary<string, VirtualProperty> { ["Minimum"] = new() { Expression = "0", DataType = VirtualDataType.Number } }
            }
        };
        var editor = Render();
        await editor.ShowTabAsync("properties");

        // Act
        await editor.SelectEntryAsync("A@Minimum");

        // Assert
        Assert.NotEmpty(editor.FindAll("[data-testid=virtual-source]"));
        Assert.Empty(editor.FindAll("[data-testid=virtual-source-integral]"));
    }
}
