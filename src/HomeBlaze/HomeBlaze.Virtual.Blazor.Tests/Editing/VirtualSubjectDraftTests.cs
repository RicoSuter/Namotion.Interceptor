using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Metadata;
using HomeBlaze.Virtual.Blazor.Editing;
using HomeBlaze.Virtual.Model;
using HomeBlaze.Virtual.Validation;

namespace HomeBlaze.Virtual.Blazor.Tests.Editing;

public class VirtualSubjectDraftTests
{
    [Fact]
    public void WhenADraftIsCreatedFromPropertiesAndConvertedBack_ThenThePropertiesAreTheSame()
    {
        // Arrange
        var properties = new Dictionary<string, VirtualProperty>
        {
            ["Pv"] = new()
            {
                Properties = new Dictionary<string, VirtualProperty>
                {
                    ["Power"] = new()
                    {
                        Path = "/Meter/Power",
                        DataType = VirtualDataType.Number,
                        State = new VirtualState { Title = "PV", Unit = StateUnit.Watt, IsCumulative = true },
                        Attributes = new Dictionary<string, VirtualProperty> { ["Maximum"] = new() { Expression = "10", DataType = VirtualDataType.Number } }
                    },
                    ["Energy"] = new()
                    {
                        Integral = "Power",
                        DataType = VirtualDataType.Number,
                        State = new VirtualState { Unit = StateUnit.WattHour, IsCumulative = true }
                    }
                }
            }
        };

        // Act
        var result = VirtualSubjectDraft.From("Solar", properties).ToProperties();

        // Assert
        var power = result!["Pv"].Properties!["Power"];
        Assert.Equal("/Meter/Power", power.Path);
        Assert.Equal(VirtualDataType.Number, power.DataType);
        Assert.Equal(new VirtualState { Title = "PV", Unit = StateUnit.Watt, IsCumulative = true }, power.State);
        Assert.Equal("10", power.Attributes!["Maximum"].Expression);
        Assert.Equal(properties["Pv"].Properties!["Energy"], result["Pv"].Properties!["Energy"]);
    }

    [Fact]
    public void WhenEntriesAreNull_ThenTheDraftHasThemAsEmptyExpressions()
    {
        // Arrange
        var properties = new Dictionary<string, VirtualProperty>
        {
            ["Null"] = null!,
            ["Pv"] = new() { Properties = new Dictionary<string, VirtualProperty> { ["Null"] = null! } },
            ["Power"] = new()
            {
                Expression = "1",
                DataType = VirtualDataType.Number,
                Attributes = new Dictionary<string, VirtualProperty> { ["Null"] = null! }
            }
        };

        // Act
        var draft = VirtualSubjectDraft.From("Solar", properties);

        // Assert
        Assert.All(["Null", "Pv/Null", "Power@Null"], path => Assert.Equal(VirtualEntryKind.Expression, draft.Find(path)!.Kind));
        Assert.Equal(["Null", "Pv/Null", "Power@Null"], draft.Validate().Select(issue => issue.Path));
    }

    [Fact]
    public void WhenAPropertyIsAddedToASelectedProperty_ThenItGoesToItsSubject()
    {
        // Arrange
        var draft = VirtualSubjectDraft.From(null, null);
        var group = draft.AddSubject(null);
        var first = draft.AddProperty(group);

        // Act
        var second = draft.AddProperty(first);

        // Assert
        Assert.Same(group, second.Parent);
        Assert.Equal(["Property", "Property2"], group.Properties.Select(entry => entry.Name));
        Assert.Equal("Group/Property2", second.GetPath());
    }

    [Fact]
    public void WhenAnAttributeIsAdded_ThenItsPathUsesTheAttributeSeparator()
    {
        // Arrange
        var draft = VirtualSubjectDraft.From(null, null);
        var property = draft.AddProperty(null);

        // Act
        var attribute = draft.AddAttribute(property);

        // Assert
        Assert.Equal("Property@Minimum", attribute.GetPath());
    }

    [Fact]
    public void WhenTwoEntriesShareAName_ThenTheDraftReportsIt()
    {
        // Arrange
        var draft = VirtualSubjectDraft.From(null, null);
        draft.AddProperty(null);
        var second = draft.AddProperty(null);
        second.Name = "Property";

        // Act
        var issues = draft.Validate();

        // Assert
        Assert.Contains(issues, issue => issue.Path == "Property" && issue.Message == "The name is used twice at this level.");
    }

    [Fact]
    public void WhenAnEntryIsRemoved_ThenItsChildrenGoWithIt()
    {
        // Arrange
        var draft = VirtualSubjectDraft.From(null, null);
        var group = draft.AddSubject(null);
        draft.AddProperty(group);

        // Act
        draft.Remove(group);

        // Assert
        Assert.Empty(draft.Properties);
        Assert.Null(draft.ToProperties());
    }

    [Fact]
    public void WhenAnExpressionIsEmpty_ThenTheDraftReportsTheIssueOfTheValidator()
    {
        // Arrange
        var draft = VirtualSubjectDraft.From(null, null);
        draft.AddProperty(null);

        // Act
        var issues = draft.Validate();

        // Assert
        Assert.Single(issues, issue => issue.Path == "Property");
    }

    [Fact]
    public void WhenAStateTargetIsTakenOver_ThenTheEntryBecomesStateWithItsTypeUnitAndTitle()
    {
        // Arrange
        var draft = VirtualSubjectDraft.From(null, null);
        var entry = draft.AddProperty(null);
        entry.IsState = false;
        entry.DataType = VirtualDataType.Text;
        entry.Title = " ";

        // Act
        entry.TakeOver(typeof(int), new StateMetadata { Title = "Target speed", Unit = StateUnit.Hertz });

        // Assert
        Assert.True(entry.IsState);
        Assert.Equal(VirtualDataType.Number, entry.DataType);
        Assert.Equal(StateUnit.Hertz, entry.Unit);
        Assert.Equal("Target speed", entry.Title);
    }

    [Fact]
    public void WhenATargetWithoutStateIsTakenOver_ThenTheUnitIsClearedAndTheTitleKept()
    {
        // Arrange
        var draft = VirtualSubjectDraft.From(null, null);
        var entry = draft.AddProperty(null);
        entry.Unit = StateUnit.Watt;
        entry.Title = "Mine";

        // Act
        entry.TakeOver(typeof(bool), state: null);

        // Assert
        Assert.Equal(VirtualDataType.Boolean, entry.DataType);
        Assert.Null(entry.Unit);
        Assert.Equal("Mine", entry.Title);
    }

    [Fact]
    public void WhenTheUnitIsDefault_ThenItIsSavedAsNone()
    {
        // Arrange
        var draft = VirtualSubjectDraft.From(null, null);
        var entry = draft.AddProperty(null);
        entry.Expression = "1";
        entry.Unit = StateUnit.Default;

        // Act
        var result = draft.ToProperties();

        // Assert
        Assert.Null(result!["Property"].State!.Unit);
    }

    [Fact]
    public void WhenAnEntryReadsAnotherVirtualSubjectThatReadsIt_ThenTheDraftHasAnIssueNamingTheChain()
    {
        // Arrange
        var draft = VirtualSubjectDraft.From("First", new Dictionary<string, VirtualProperty>
        {
            ["A"] = new() { Expression = "/Second/B + 1", DataType = VirtualDataType.Number }
        });
        var otherSubjects = new Dictionary<string, VirtualEntries>
        {
            ["/Second"] = new VirtualEntries(new Dictionary<string, VirtualProperty> { ["B"] = new() { Expression = "/First/A + 1", DataType = VirtualDataType.Number } }, VirtualSubject.EntryRules)
        };

        // Act
        var issues = draft.Validate("/First", otherSubjects);

        // Assert: the editor disables Save while the draft has an issue.
        var issue = Assert.Single(issues);
        Assert.Equal("A", issue.Path);
        Assert.Equal("The entry reads itself through /Second/B.", issue.Message);
    }

    [Theory]
    [InlineData(null, StateUnit.WattHour)]
    [InlineData(StateUnit.Watt, StateUnit.WattHour)]
    [InlineData(StateUnit.Kilowatt, StateUnit.KilowattHour)]
    [InlineData(StateUnit.KilowattHour, StateUnit.KilowattHour)]
    public void WhenAnEntryBecomesAnIntegral_ThenItHasTheUnitOfTheSum(StateUnit? unit, StateUnit expected)
    {
        // Arrange
        var entry = new VirtualEntryDraft("Energy", VirtualEntryKind.Expression, isAttribute: false, parent: null) { Unit = unit };

        // Act
        entry.SetKind(VirtualEntryKind.Integral);

        // Assert
        Assert.Equal(expected, entry.Unit);
    }

    [Fact]
    public void WhenADraftWithAJsonEntryIsConvertedBack_ThenTheEntryIsTheSameAndReportedAsAnIssue()
    {
        // Arrange
        var json = new VirtualProperty { Json = "power", Source = "meter", DataType = VirtualDataType.Number, State = new VirtualState() };
        var properties = new Dictionary<string, VirtualProperty> { ["Power"] = json };

        // Act
        var draft = VirtualSubjectDraft.From("Solar", properties);

        // Assert: a virtual subject cannot read JSON, so Save stays disabled, and the entry is not lost.
        Assert.Equal(VirtualEntryKind.Json, draft.Find("Power")!.Kind);
        Assert.Equal(json, draft.ToProperties()!["Power"]);
        Assert.Contains(draft.Validate(), issue => issue.Path == "Power" && issue.Message == "A virtual subject cannot read JSON; use an HTTP subject.");
    }

    [Fact]
    public void WhenAJsonEntryBecomesAnExpressionAndBack_ThenItKeepsItsQueryAndSource()
    {
        // Arrange
        var draft = VirtualSubjectDraft.From(null, new Dictionary<string, VirtualProperty>
        {
            ["Power"] = new() { Json = "power", Source = "meter", DataType = VirtualDataType.Number }
        });
        var entry = draft.Find("Power")!;

        // Act
        entry.SetKind(VirtualEntryKind.Expression);
        var asExpression = draft.ToProperties()!["Power"];
        entry.SetKind(VirtualEntryKind.Json);

        // Assert
        Assert.Null(asExpression.Json);
        Assert.Null(asExpression.Source);
        Assert.Equal(new VirtualProperty { Json = "power", Source = "meter", DataType = VirtualDataType.Number }, draft.ToProperties()!["Power"]);
    }

    [Fact]
    public void WhenAnItemEntryHasASourceInTheConfiguration_ThenItSavesWithoutIt()
    {
        // Arrange
        var draft = VirtualSubjectDraft.From(null, new Dictionary<string, VirtualProperty>
        {
            ["Channels"] = new()
            {
                Json = "channels",
                Source = "meter",
                Key = "id",
                Items = new Dictionary<string, VirtualProperty>
                {
                    ["Snr"] = new() { Json = "snr", Source = "meter", DataType = VirtualDataType.Number }
                }
            }
        });

        // Act
        var saved = draft.ToProperties()!["Channels"];

        // Assert
        Assert.Equal("meter", saved.Source);
        Assert.Equal(new VirtualProperty { Json = "snr", DataType = VirtualDataType.Number }, saved.Items!["Snr"]);
    }
}
