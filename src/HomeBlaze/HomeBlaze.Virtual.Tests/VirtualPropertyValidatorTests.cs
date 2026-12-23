using System.Collections.Immutable;
using HomeBlaze.Virtual.Json;
using HomeBlaze.Virtual.Model;
using HomeBlaze.Virtual.Validation;

namespace HomeBlaze.Virtual.Tests;

public class VirtualPropertyValidatorTests
{
    private static readonly VirtualProperty Valid = new() { Expression = "1", DataType = VirtualDataType.Number };

    private static VirtualProperty Expression(string text) => new() { Expression = text, DataType = VirtualDataType.Number };

    private static VirtualEntries Entries(IReadOnlyDictionary<string, VirtualProperty>? properties) => new(properties, VirtualSubject.EntryRules);

    // Validates the entries of a virtual subject.
    private static ImmutableArray<VirtualPropertyIssue> Validate(
        IReadOnlyDictionary<string, VirtualProperty>? properties, string? ownPath = null, IReadOnlyDictionary<string, VirtualEntries>? otherSubjects = null) =>
        VirtualPropertyValidator.Validate(Entries(properties), ownPath, otherSubjects);

    [Fact]
    public void WhenEveryEntryIsValid_ThenThereIsNoIssue()
    {
        // Arrange
        var properties = new Dictionary<string, VirtualProperty>
        {
            ["Pv"] = new() { Properties = new Dictionary<string, VirtualProperty>
            {
                ["Power"] = new() { Path = "/Meter/Power", DataType = VirtualDataType.Number, State = new VirtualState { Title = "PV" },
                    Attributes = new Dictionary<string, VirtualProperty> { ["Maximum"] = Valid } },
                ["Double"] = Expression("Power * 2")
            } }
        };

        // Act
        var issues = Validate(properties, "/Solar");

        // Assert
        Assert.Empty(issues);
    }

    public static TheoryData<VirtualProperty?, string> NullEntries => new()
    {
        { null, "Power" },
        { new VirtualProperty { Properties = new Dictionary<string, VirtualProperty> { ["Inner"] = null! } }, "Power/Inner" },
        { Valid with { Attributes = new Dictionary<string, VirtualProperty> { ["Maximum"] = null! } }, "Power@Maximum" }
    };

    [Theory]
    [MemberData(nameof(NullEntries))]
    public void WhenAnEntryIsNull_ThenItIsAnIssueLikeAnEntryWithoutAKind(VirtualProperty? entry, string path)
    {
        // Arrange
        var properties = new Dictionary<string, VirtualProperty> { ["Power"] = entry! };
        var otherSubjects = new Dictionary<string, VirtualEntries> { ["/Other"] = Entries(properties) };

        // Act
        var issues = Validate(properties, "/Solar", otherSubjects);

        // Assert
        Assert.Equal(new VirtualPropertyIssue(path, VirtualIssueField.Kind, "An entry has exactly one of expression, path, integral, json or properties."), Assert.Single(issues));
    }

    [Theory]
    [InlineData("1abc")]
    [InlineData("a-b")]
    [InlineData("")]
    public void WhenANameIsNoIdentifier_ThenItIsAnIssueOfTheName(string name)
    {
        // Act
        var issues = Validate(new Dictionary<string, VirtualProperty> { [name] = Valid });

        // Assert
        Assert.Equal(VirtualIssueField.Name, Assert.Single(issues).Field);
    }

    [Theory]
    [InlineData("Title")]
    [InlineData("Properties")]
    [InlineData("Status")]
    [InlineData("StatusMessage")]
    [InlineData("IconName")]
    [InlineData("IconColor")]
    public void WhenARootNameIsTakenByTheVirtualSubject_ThenItIsAnIssue(string name)
    {
        // Act
        var issues = Validate(new Dictionary<string, VirtualProperty> { [name] = Valid });

        // Assert
        var issue = Assert.Single(issues);
        Assert.Equal(name, issue.Path);
        Assert.Equal(VirtualIssueField.Name, issue.Field);
        Assert.Equal($"The name {name} is taken by a property of the virtual subject.", issue.Message);
    }

    [Fact]
    public void WhenANestedNameIsTakenByTheNestedSubject_ThenItIsAnIssue()
    {
        // Arrange
        var properties = new Dictionary<string, VirtualProperty>
        {
            ["Pv"] = new() { Properties = new Dictionary<string, VirtualProperty> { ["Title"] = Valid, ["Status"] = Valid } }
        };

        // Act
        var issues = Validate(properties);

        // Assert
        var issue = Assert.Single(issues);
        Assert.Equal("Pv/Title", issue.Path);
        Assert.Equal("The name Title is taken by a property of the nested subject.", issue.Message);
    }

    [Theory]
    [MemberData(nameof(MalformedEntries))]
    public void WhenAnEntryIsMalformed_ThenTheIssueSaysWhyAtItsField(VirtualProperty entry, string message, VirtualIssueField field)
    {
        // Act
        var issues = Validate(new Dictionary<string, VirtualProperty> { ["A"] = entry });

        // Assert
        Assert.Equal(new VirtualPropertyIssue("A", field, message), Assert.Single(issues));
    }

    public static TheoryData<VirtualProperty, string, VirtualIssueField> MalformedEntries() => new()
    {
        { new() { Expression = "1", Path = "/x/y", DataType = VirtualDataType.Number }, "An entry has exactly one of expression, path, integral, json or properties.", VirtualIssueField.Kind },
        { new() { Expression = "1" }, "A data type is required.", VirtualIssueField.DataType },
        { new() { Expression = "1", DataType = (VirtualDataType)99 }, "The data type is not known.", VirtualIssueField.DataType },
        { new() { Path = "/x/y", DataType = (VirtualDataType)99 }, "The data type is not known.", VirtualIssueField.DataType },
        { new() { Properties = new Dictionary<string, VirtualProperty>(), DataType = VirtualDataType.Number }, "A nested subject has no data type, state or attributes.", VirtualIssueField.Entry },
        { Expression(""), "An expression is required.", VirtualIssueField.Value },
        { Expression("  "), "An expression is required.", VirtualIssueField.Value },
        { new() { Expression = "1", Integral = "1", DataType = VirtualDataType.Number }, "An entry has exactly one of expression, path, integral, json or properties.", VirtualIssueField.Kind },
        { new() { Integral = "Power", DataType = VirtualDataType.Text, State = new VirtualState() }, "An integral needs the data type Number.", VirtualIssueField.DataType },
        { new() { Integral = "Power", DataType = VirtualDataType.Number }, "An integral needs state, as it continues from its recorded history.", VirtualIssueField.Entry },
        { new() { Integral = " ", DataType = VirtualDataType.Number, State = new VirtualState() }, "An expression is required.", VirtualIssueField.Value },
        {
            new() { Integral = "Power", DataType = VirtualDataType.Number, State = new VirtualState(),
                Attributes = new Dictionary<string, VirtualProperty> { ["IntegralSource"] = Valid } },
            "The attribute name IntegralSource is taken by the integral.",
            VirtualIssueField.Entry
        }
    };

    [Fact]
    public void WhenAnAttributeHoldsProperties_ThenItIsAnIssueAtItsPath()
    {
        // Act
        var issues = Validate(new Dictionary<string, VirtualProperty>
        {
            ["A"] = Valid with { Attributes = new Dictionary<string, VirtualProperty> { ["Max"] = new() { Properties = new Dictionary<string, VirtualProperty>() } } }
        });

        // Assert
        var issue = Assert.Single(issues);
        Assert.Equal("A@Max", issue.Path);
        Assert.Equal(VirtualIssueField.Kind, issue.Field);
        Assert.Equal("An attribute cannot hold properties.", issue.Message);
    }

    [Fact]
    public void WhenAnExpressionDoesNotParse_ThenTheIssueHasTheMessageOfTheParser()
    {
        // Act
        var issues = Validate(new Dictionary<string, VirtualProperty> { ["A"] = Expression("(1") });

        // Assert
        Assert.Contains("at position", Assert.Single(issues).Message);
    }

    [Fact]
    public void WhenAnEntryIsInvalid_ThenItsChildrenAreNotChecked()
    {
        // Act
        var issues = Validate(new Dictionary<string, VirtualProperty>
        {
            ["1bad"] = new() { Properties = new Dictionary<string, VirtualProperty> { ["2bad"] = Valid } }
        });

        // Assert
        Assert.Equal("1bad", Assert.Single(issues).Path);
    }

    [Fact]
    public void WhenSiblingsReadEachOther_ThenBothAreIssues()
    {
        // Act
        var issues = Validate(new Dictionary<string, VirtualProperty> { ["A"] = Expression("B + 1"), ["B"] = Expression("A + 1") });

        // Assert
        Assert.Equal(["A", "B"], issues.Select(issue => issue.Path).Order());
        Assert.All(issues, issue => Assert.Equal((VirtualIssueField.Value, "The entry reads itself through other entries."), (issue.Field, issue.Message)));
    }

    [Fact]
    public void WhenAnEntryReadsItselfThroughTheAbsolutePathOfTheSubject_ThenItIsAnIssue()
    {
        // Act
        var issues = Validate(new Dictionary<string, VirtualProperty> { ["A"] = Expression("/Solar/A + 1") }, "/Solar");

        // Assert
        Assert.Equal("A", Assert.Single(issues).Path);
    }

    [Fact]
    public void WhenANestedEntryReadsUpwardsIntoACycle_ThenTheCycleIsFound()
    {
        // Arrange
        var properties = new Dictionary<string, VirtualProperty>
        {
            ["Pv"] = new() { Properties = new Dictionary<string, VirtualProperty> { ["A"] = Expression("../B") } },
            ["B"] = Expression("Pv/A")
        };

        // Act
        var issues = Validate(properties);

        // Assert
        Assert.Equal(["B", "Pv/A"], issues.Select(issue => issue.Path).Order());
    }

    [Theory]
    [InlineData("/Solar/Pv/A")]
    [InlineData("//Solar/Pv/A")]
    [InlineData("./A")]
    [InlineData("../Pv/A")]
    [InlineData("../../Solar/Pv/A")]
    public void WhenANestedEntryReadsItselfThroughAnotherSpellingOfItsPath_ThenItIsAnIssue(string path)
    {
        // Arrange
        var properties = new Dictionary<string, VirtualProperty>
        {
            ["Pv"] = new() { Properties = new Dictionary<string, VirtualProperty> { ["A"] = Expression(path + " + 1") } }
        };

        // Act
        var issues = Validate(properties, "/Solar");

        // Assert
        Assert.Equal("Pv/A", Assert.Single(issues).Path);
    }

    [Theory]
    [InlineData("../Solar/A + 1", "1", "A")]
    [InlineData("../Solar/B", "A", "A,B")]
    public void WhenARelativePathLeavesTheSubjectAndComesBack_ThenTheCycleIsFound(string first, string second, string expected)
    {
        // Act
        var issues = Validate(
            new Dictionary<string, VirtualProperty> { ["A"] = Expression(first), ["B"] = Expression(second) }, "/Solar");

        // Assert
        Assert.Equal(expected.Split(','), issues.Select(issue => issue.Path).Order());
    }

    [Theory]
    [InlineData("/Other/A")]
    [InlineData("/SolarPanel/A")]
    [InlineData("../A")]
    public void WhenAnEntryReadsAPathOutsideTheSubject_ThenItIsNoCycle(string path)
    {
        // Act
        var issues = Validate(new Dictionary<string, VirtualProperty> { ["A"] = Expression(path + " + 1") }, "/Solar");

        // Assert
        Assert.Empty(issues);
    }

    [Fact]
    public void WhenAnAttributeReadsItself_ThenItIsAnIssue()
    {
        // Act
        var issues = Validate(new Dictionary<string, VirtualProperty>
        {
            ["A"] = Valid with { Attributes = new Dictionary<string, VirtualProperty> { ["Max"] = Expression("A@Max + 1") } }
        });

        // Assert
        Assert.Equal("A@Max", Assert.Single(issues).Path);
    }

    [Fact]
    public void WhenAnEntryReadsACycleWithoutBeingPartOfIt_ThenOnlyTheEntriesOfTheCycleAreIssues()
    {
        // Act
        var issues = Validate(
            new Dictionary<string, VirtualProperty> { ["A"] = Expression("B"), ["B"] = Expression("A"), ["C"] = Expression("A") });

        // Assert
        Assert.Equal(["A", "B"], issues.Select(issue => issue.Path).Order());
    }

    [Fact]
    public void WhenAnEntryReadsAnotherVirtualSubjectThatReadsIt_ThenTheIssueNamesTheChain()
    {
        // Arrange
        var otherSubjects = new Dictionary<string, VirtualEntries>
        {
            ["/Second"] = Entries(new Dictionary<string, VirtualProperty> { ["B"] = Expression("/Third/C + 1") }),
            ["/Third"] = Entries(new Dictionary<string, VirtualProperty> { ["C"] = Expression("/First/A + 1") })
        };

        // Act
        var issues = Validate(
            new Dictionary<string, VirtualProperty> { ["A"] = Expression("/Second/B + 1"), ["Other"] = Valid }, "/First", otherSubjects);

        // Assert
        var issue = Assert.Single(issues);
        Assert.Equal("A", issue.Path);
        Assert.Equal(VirtualIssueField.Value, issue.Field);
        Assert.Equal("The entry reads itself through /Second/B -> /Third/C.", issue.Message);
    }

    [Fact]
    public void WhenABindingReadsAnotherVirtualSubjectThatReadsIt_ThenItIsAnIssue()
    {
        // Arrange
        var otherSubjects = new Dictionary<string, VirtualEntries>
        {
            ["/Second"] = Entries(new Dictionary<string, VirtualProperty> { ["B"] = Expression("../First/Pv/A") })
        };
        var properties = new Dictionary<string, VirtualProperty>
        {
            ["Pv"] = new() { Properties = new Dictionary<string, VirtualProperty> { ["A"] = new() { Path = "/Second/B", DataType = VirtualDataType.Number } } }
        };

        // Act
        var issues = Validate(properties, "/First", otherSubjects);

        // Assert
        var issue = Assert.Single(issues);
        Assert.Equal("Pv/A", issue.Path);
        Assert.Equal("The entry reads itself through /Second/B.", issue.Message);
    }

    [Fact]
    public void WhenAVirtualSubjectInACollectionReadsAnotherThatReadsIt_ThenItIsAnIssue()
    {
        // Arrange
        var otherSubjects = new Dictionary<string, VirtualEntries>
        {
            ["/Second"] = Entries(new Dictionary<string, VirtualProperty> { ["B"] = Expression("/Items[0]/A + 1") })
        };

        // Act
        var issues = Validate(new Dictionary<string, VirtualProperty> { ["A"] = Expression("/Second/B + 1") }, "/Items[0]", otherSubjects);

        // Assert
        Assert.Equal("The entry reads itself through /Second/B.", Assert.Single(issues).Message);
    }

    [Fact]
    public void WhenAnEntryReadsAnotherVirtualSubjectThatReadsADevice_ThenItIsNoIssue()
    {
        // Arrange
        var otherSubjects = new Dictionary<string, VirtualEntries>
        {
            ["/Second"] = Entries(new Dictionary<string, VirtualProperty> { ["B"] = Expression("/Meter/Power + 1") })
        };

        // Act
        var issues = Validate(new Dictionary<string, VirtualProperty> { ["A"] = Expression("/Second/B + 1") }, "/First", otherSubjects);

        // Assert
        Assert.Empty(issues);
    }

    [Fact]
    public void WhenAnAttributeIsAnIntegral_ThenItIsAnIssue()
    {
        // Arrange
        var integral = new VirtualProperty { Integral = "Power", DataType = VirtualDataType.Number, State = new VirtualState() };
        var owner = Valid with { Attributes = new Dictionary<string, VirtualProperty> { ["Total"] = integral } };

        // Act
        var issues = Validate(new Dictionary<string, VirtualProperty> { ["Owner"] = owner });

        // Assert
        Assert.Equal(new VirtualPropertyIssue("Owner@Total", VirtualIssueField.Kind, "An attribute cannot be an integral."), Assert.Single(issues));
    }

    [Fact]
    public void WhenAnIntegralReadsItself_ThenItIsACycle()
    {
        // Arrange
        var integral = new VirtualProperty { Integral = "Double", DataType = VirtualDataType.Number, State = new VirtualState() };

        // Act
        var issues = Validate(new Dictionary<string, VirtualProperty> { ["Total"] = integral, ["Double"] = Expression("Total * 2") });

        // Assert
        Assert.Equal(["Total", "Double"], issues.Select(issue => issue.Path));
    }

    [Fact]
    public void WhenAnotherSubjectHasOtherReservedNames_ThenACycleThroughItIsFound()
    {
        // Arrange
        var checkedRules = new VirtualEntryRules("first subject", ["Power"]);
        var otherRules = new VirtualEntryRules("second subject", ["Status"]);
        var otherSubjects = new Dictionary<string, VirtualEntries>
        {
            ["/Second"] = new(new Dictionary<string, VirtualProperty> { ["Power"] = Expression("/First/A + 1") }, otherRules)
        };
        var entries = new VirtualEntries(new Dictionary<string, VirtualProperty> { ["A"] = Expression("/Second/Power + 1") }, checkedRules);

        // Act
        var issues = VirtualPropertyValidator.Validate(entries, "/First", otherSubjects);

        // Assert
        var issue = Assert.Single(issues);
        Assert.Equal("A", issue.Path);
        Assert.Equal("The entry reads itself through /Second/Power.", issue.Message);
    }

    [Fact]
    public void WhenAnEntryHasAReservedName_ThenTheMessageNamesTheSubjectOfTheRules()
    {
        // Arrange
        var entries = new VirtualEntries(new Dictionary<string, VirtualProperty> { ["Power"] = Valid }, new VirtualEntryRules("device", ["Power"]));

        // Act
        var issues = VirtualPropertyValidator.Validate(entries, null, null, out _);

        // Assert
        Assert.Equal(new VirtualPropertyIssue("Power", VirtualIssueField.Name, "The name Power is taken by a property of the device."), Assert.Single(issues));
    }

    private static readonly VirtualEntryRules HttpRules = new("HTTP subject", ["Title"], ["Meter", "Grid"]);

    private static ImmutableArray<VirtualPropertyIssue> ValidateHttp(IReadOnlyDictionary<string, VirtualProperty> properties) =>
        VirtualPropertyValidator.Validate(new VirtualEntries(properties, HttpRules), null, null, out _);

    private static VirtualProperty Json(string query = "$.power", string? source = "Meter", VirtualDataType dataType = VirtualDataType.Number) =>
        new() { Json = query, Source = source, DataType = dataType };

    [Fact]
    public void WhenAJsonEntryIsInAnHttpSubject_ThenThereIsNoIssue()
    {
        // Act
        var issues = ValidateHttp(new Dictionary<string, VirtualProperty>
        {
            ["Power"] = Json() with { Attributes = new Dictionary<string, VirtualProperty> { ["Maximum"] = Valid } },
            ["Nested"] = new() { Properties = new Dictionary<string, VirtualProperty> { ["Grid"] = Json("$.grid.w", "Grid") } },
            ["Channels"] = Json("$.channels[*]") with { Aggregate = VirtualAggregate.Count },
            ["WorstSnr"] = Json("$.channels[?@.locked == true].snr") with { Aggregate = VirtualAggregate.Minimum },
            ["Modulation"] = Json("$.channels[*].modulation", dataType: VirtualDataType.Text) with { Aggregate = VirtualAggregate.First },
            ["LastEvent"] = Json("$.events[*].time", dataType: VirtualDataType.DateTime) with { Aggregate = VirtualAggregate.First },
            ["Double"] = Expression("Power * 2")
        });

        // Assert
        Assert.Empty(issues);
    }

    [Fact]
    public void WhenAJsonEntryIsInAVirtualSubject_ThenItIsAnIssue()
    {
        // Act
        var issues = Validate(new Dictionary<string, VirtualProperty> { ["Power"] = Json() });

        // Assert
        Assert.Equal(new VirtualPropertyIssue("Power", VirtualIssueField.Kind, "A virtual subject cannot read JSON; use an HTTP subject."), Assert.Single(issues));
    }

    public static TheoryData<VirtualProperty, string, VirtualIssueField> MalformedJsonEntries() => new()
    {
        { Json(source: null), "A JSON entry needs a source.", VirtualIssueField.Source },
        { Json(source: " "), "A JSON entry needs a source.", VirtualIssueField.Source },
        { Json(source: "Unknown"), "There is no source named Unknown.", VirtualIssueField.Source },
        { Json(source: "meter"), "There is no source named meter.", VirtualIssueField.Source },
        { Valid with { Source = "Meter" }, "Only a JSON entry has a source.", VirtualIssueField.Source },
        { new() { Source = "Meter", Properties = new Dictionary<string, VirtualProperty>() }, "Only a JSON entry has a source.", VirtualIssueField.Source },
        { Json() with { Expression = "1" }, "An entry has exactly one of expression, path, integral, json or properties.", VirtualIssueField.Kind },
        { Json() with { DataType = null }, "A data type is required.", VirtualIssueField.DataType },
        { Json() with { DataType = (VirtualDataType)99 }, "The data type is not known.", VirtualIssueField.DataType },
        { Json(" "), "The query is empty.", VirtualIssueField.Value },
        { Json("$..power"), "The query has '..' at 1, which is not supported.", VirtualIssueField.Value },
        { Json() with { Attributes = new Dictionary<string, VirtualProperty> { ["Max"] = Json() } }, "An attribute cannot be a JSON entry.", VirtualIssueField.Kind },
        { Valid with { Aggregate = VirtualAggregate.Sum }, "Only a JSON entry has an aggregate.", VirtualIssueField.Aggregate },
        { new() { Path = "/Meter/Power", DataType = VirtualDataType.Number, Aggregate = VirtualAggregate.Sum }, "Only a JSON entry has an aggregate.", VirtualIssueField.Aggregate },
        { new() { Properties = new Dictionary<string, VirtualProperty>(), Aggregate = VirtualAggregate.Sum }, "Only a JSON entry has an aggregate.", VirtualIssueField.Aggregate },
        { Json("$.channels[*]", dataType: VirtualDataType.Text) with { Aggregate = VirtualAggregate.Count }, "The aggregate Count needs the data type Number.", VirtualIssueField.DataType },
        { Json("$.channels[*]", dataType: VirtualDataType.Boolean) with { Aggregate = VirtualAggregate.Count }, "The aggregate Count needs the data type Number.", VirtualIssueField.DataType },
        { Json("$.channels[*].time", dataType: VirtualDataType.DateTime) with { Aggregate = VirtualAggregate.Sum }, "The aggregate Sum gives a number, so it cannot have the data type DateTime.", VirtualIssueField.DataType },
        { Json("$.channels[*].time", dataType: VirtualDataType.DateTime) with { Aggregate = VirtualAggregate.Minimum }, "The aggregate Minimum gives a number, so it cannot have the data type DateTime.", VirtualIssueField.DataType },
        { Json("$.channels[*].time", dataType: VirtualDataType.DateTime) with { Aggregate = VirtualAggregate.Maximum }, "The aggregate Maximum gives a number, so it cannot have the data type DateTime.", VirtualIssueField.DataType },
        { Json() with { Aggregate = VirtualAggregate.Maximum }, "The aggregate needs a query that selects several values, such as $.channels[*].power.", VirtualIssueField.Aggregate },
        { Json("$.channels[*]") with { Aggregate = (VirtualAggregate)99 }, "The aggregate 99 is not known.", VirtualIssueField.Aggregate }
    };

    [Theory]
    [MemberData(nameof(MalformedJsonEntries))]
    public void WhenAJsonEntryIsMalformed_ThenTheIssueSaysWhyAtItsField(VirtualProperty entry, string message, VirtualIssueField field)
    {
        // Act
        var issues = ValidateHttp(new Dictionary<string, VirtualProperty> { ["A"] = entry });

        // Assert
        var issue = Assert.Single(issues);
        Assert.Equal((field, message), (issue.Field, issue.Message));
    }

    private static VirtualProperty Dictionary(
        IReadOnlyDictionary<string, VirtualProperty>? items = null, string? key = "$.id", string? source = "Meter") =>
        new()
        {
            Json = "$.channels[*]", Source = source, Key = key,
            Items = items ?? new Dictionary<string, VirtualProperty> { ["Snr"] = Json("$.snr", source: null) }
        };

    private static VirtualProperty Item(string query = "$.snr", VirtualDataType? dataType = VirtualDataType.Number) =>
        new() { Json = query, DataType = dataType };

    private static IReadOnlyDictionary<string, VirtualProperty> Items(params (string Name, VirtualProperty Entry)[] entries) =>
        entries.ToDictionary(entry => entry.Name, entry => entry.Entry);

    private static IReadOnlyDictionary<string, VirtualProperty> Attributes(VirtualProperty attribute) =>
        new Dictionary<string, VirtualProperty> { ["Max"] = attribute };

    private static string ParseError(string query)
    {
        Assert.False(JsonQuery.TryParse(query, null, out _, out var error));
        return error;
    }

    private const string ItemMessage = "An item entry is a JSON entry without a source or an expression.";
    private const string SingularQueryMessage = "A dictionary needs a query that selects its items, such as $.channels[*].";
    private const string NotSingularKeyMessage = "The key needs a query that selects one value, such as $.channelId.";

    public static TheoryData<VirtualProperty, string, string, VirtualIssueField> InvalidDictionaries() => new()
    {
        { Dictionary() with { Source = null }, "Channels", "A JSON entry needs a source.", VirtualIssueField.Source },
        { Dictionary(source: "Unknown"), "Channels", "There is no source named Unknown.", VirtualIssueField.Source },
        { Dictionary() with { Json = null }, "Channels", "A dictionary needs a json query.", VirtualIssueField.Value },
        { Dictionary() with { DataType = VirtualDataType.Number }, "Channels", "A dictionary has no data type, state or attributes.", VirtualIssueField.Entry },
        { Dictionary() with { State = new VirtualState() }, "Channels", "A dictionary has no data type, state or attributes.", VirtualIssueField.Entry },
        { Dictionary() with { Attributes = Attributes(Valid) }, "Channels", "A dictionary has no data type, state or attributes.", VirtualIssueField.Entry },
        { Dictionary() with { Expression = "1" }, "Channels", "An entry has exactly one of expression, path, integral, json or properties.", VirtualIssueField.Kind },
        { Dictionary() with { Json = "$[" }, "Channels", ParseError("$["), VirtualIssueField.Value },
        { Dictionary() with { Json = " " }, "Channels", "The query is empty.", VirtualIssueField.Value },
        { Dictionary(key: "$["), "Channels", ParseError("$["), VirtualIssueField.Key },
        { Dictionary() with { Json = "$.channels" }, "Channels", SingularQueryMessage, VirtualIssueField.Value },
        { Dictionary() with { Json = "$.channels[0]" }, "Channels", SingularQueryMessage, VirtualIssueField.Value },
        { Dictionary() with { Json = "$" }, "Channels", SingularQueryMessage, VirtualIssueField.Value },
        { Dictionary(key: "$.ids[*]"), "Channels", NotSingularKeyMessage, VirtualIssueField.Key },
        { Dictionary(key: "$.info.*"), "Channels", NotSingularKeyMessage, VirtualIssueField.Key },
        { Dictionary(key: "$.ids[?@.a > 1]"), "Channels", NotSingularKeyMessage, VirtualIssueField.Key },
        { Dictionary() with { Aggregate = VirtualAggregate.Count }, "Channels", "A dictionary has no aggregate.", VirtualIssueField.Aggregate },
        { Dictionary(key: null), "Channels", "A dictionary needs a key.", VirtualIssueField.Key },
        { Dictionary(key: ""), "Channels", "A dictionary needs a key.", VirtualIssueField.Key },
        { Dictionary(key: " "), "Channels", "A dictionary needs a key.", VirtualIssueField.Key },
        { Dictionary(items: Items()), "Channels", "A dictionary needs at least one item entry.", VirtualIssueField.Entry },
        { Json() with { Key = "$.id" }, "Channels", "Only a dictionary has a key.", VirtualIssueField.Key },
        { Valid with { Key = "$.id" }, "Channels", "Only a dictionary has a key.", VirtualIssueField.Key },
        { Dictionary(Items(("Snr", Item() with { Source = "Meter" }))), "Channels[*]/Snr", "An item entry has no source, as it queries the item.", VirtualIssueField.Source },
        { Dictionary(Items(("Snr", Item() with { Path = "/A" }))), "Channels[*]/Snr", ItemMessage, VirtualIssueField.Kind },
        { Dictionary(Items(("Snr", new VirtualProperty { Path = "/A", DataType = VirtualDataType.Number }))), "Channels[*]/Snr", ItemMessage, VirtualIssueField.Kind },
        { Dictionary(Items(("Snr", new VirtualProperty { Properties = new Dictionary<string, VirtualProperty>() }))), "Channels[*]/Snr", ItemMessage, VirtualIssueField.Kind },
        { Dictionary(Items(("Snr", Dictionary()))), "Channels[*]/Snr", ItemMessage, VirtualIssueField.Kind },
        { Dictionary(Items(("Title", Item()))), "Channels[*]/Title", "The name Title is taken by a property of the nested subject.", VirtualIssueField.Name },
        { Dictionary(Items(("Snr", Item(dataType: null)))), "Channels[*]/Snr", "A data type is required.", VirtualIssueField.DataType },
        { Dictionary(Items(("Snr", Item("$[")))), "Channels[*]/Snr", ParseError("$["), VirtualIssueField.Value },
        {
            Dictionary(Items(("Snr", Item() with { Aggregate = VirtualAggregate.Maximum }))), "Channels[*]/Snr",
            "The aggregate needs a query that selects several values, such as $.channels[*].power.", VirtualIssueField.Aggregate
        },
        {
            Dictionary(Items(("Count", Item("$.errors[*]", VirtualDataType.Text) with { Aggregate = VirtualAggregate.Count }))), "Channels[*]/Count",
            "The aggregate Count needs the data type Number.", VirtualIssueField.DataType
        },
        {
            Dictionary(Items(("Latest", Item("$.events[*].time", VirtualDataType.DateTime) with { Aggregate = VirtualAggregate.Maximum }))), "Channels[*]/Latest",
            "The aggregate Maximum gives a number, so it cannot have the data type DateTime.", VirtualIssueField.DataType
        },
        { Dictionary(Items(("Ratio", Valid with { Aggregate = VirtualAggregate.Sum }))), "Channels[*]/Ratio", "Only a JSON entry has an aggregate.", VirtualIssueField.Aggregate },
        {
            Dictionary(Items(("Snr", Item() with { Attributes = Attributes(new VirtualProperty { Path = "/A", DataType = VirtualDataType.Number }) }))),
            "Channels[*]/Snr@Max", ItemMessage, VirtualIssueField.Kind
        },
        { Dictionary(Items(("Snr", Item() with { Attributes = Attributes(Item()) }))), "Channels[*]/Snr@Max", "An attribute cannot be a JSON entry.", VirtualIssueField.Kind },
        { Dictionary(Items(("Snr", Item() with { Attributes = Attributes(Dictionary()) }))), "Channels[*]/Snr@Max", "An attribute cannot be a dictionary.", VirtualIssueField.Kind },
        { Valid with { Attributes = Attributes(Dictionary()) }, "Channels@Max", "An attribute cannot be a dictionary.", VirtualIssueField.Kind },
        { Valid with { Attributes = Attributes(Valid with { Key = "$.id" }) }, "Channels@Max", "Only a dictionary has a key.", VirtualIssueField.Key }
    };

    [Theory]
    [MemberData(nameof(InvalidDictionaries))]
    public void WhenADictionaryIsNotValid_ThenTheIssueSaysWhyAtItsField(VirtualProperty entry, string path, string message, VirtualIssueField field)
    {
        // Act
        var issues = ValidateHttp(new Dictionary<string, VirtualProperty> { ["Channels"] = entry });

        // Assert
        Assert.Equal(new VirtualPropertyIssue(path, field, message), Assert.Single(issues));
    }

    // Each entry has two issues, at two fields; the one of the field the editor shows higher up is reported, so that an
    // issue appearing while the user types in a field never shows above it.
    public static TheoryData<VirtualProperty, string, VirtualIssueField> EntriesWithIssuesAtTwoFields() => new()
    {
        { Dictionary(items: Items(), source: null), "A dictionary needs at least one item entry.", VirtualIssueField.Entry },
        { Dictionary(source: null) with { Json = " " }, "A JSON entry needs a source.", VirtualIssueField.Source },
        { Dictionary(key: "") with { Json = " " }, "The query is empty.", VirtualIssueField.Value },
        { Dictionary(key: "$[") with { Json = "$.channels" }, SingularQueryMessage, VirtualIssueField.Value },
        { Json(" ", source: null), "A JSON entry needs a source.", VirtualIssueField.Source },
        { Json(" ") with { Aggregate = VirtualAggregate.Maximum }, "The query is empty.", VirtualIssueField.Value },
        { Json(" ") with { DataType = null }, "The query is empty.", VirtualIssueField.Value },
        {
            Json("$.power", dataType: VirtualDataType.Text) with { Aggregate = VirtualAggregate.Count },
            "The aggregate needs a query that selects several values, such as $.channels[*].power.", VirtualIssueField.Aggregate
        },
        { Expression(" ") with { DataType = null }, "An expression is required.", VirtualIssueField.Value },
        { new() { Path = " " }, "A path is required.", VirtualIssueField.Value },
        { Json() with { Expression = "1", DataType = null }, "An entry has exactly one of expression, path, integral, json or properties.", VirtualIssueField.Kind }
    };

    [Theory]
    [MemberData(nameof(EntriesWithIssuesAtTwoFields))]
    public void WhenAnEntryHasIssuesAtTwoFields_ThenTheIssueOfTheFieldShownFirstIsReported(VirtualProperty entry, string message, VirtualIssueField field)
    {
        // Act
        var issues = ValidateHttp(new Dictionary<string, VirtualProperty> { ["Channels"] = entry });

        // Assert
        Assert.Equal(new VirtualPropertyIssue("Channels", field, message), Assert.Single(issues));
    }

    [Fact]
    public void WhenAnItemEntryHasAnAggregateOnAFilterOfTheItem_ThenItHasNoIssue()
    {
        // Act
        var issues = ValidateHttp(new Dictionary<string, VirtualProperty>
        {
            ["Channels"] = Dictionary(Items(
                ("Timeouts", Item("$.events[?@.code == 'T3']") with { Aggregate = VirtualAggregate.Count }),
                ("WorstSnr", Item("$.subcarriers[*].snr") with { Aggregate = VirtualAggregate.Minimum })))
        });

        // Assert
        Assert.Empty(issues);
    }

    [Fact]
    public void WhenADictionaryIsInAVirtualSubject_ThenItIsAnIssueWithoutKindMessage()
    {
        // Act
        var issues = Validate(new Dictionary<string, VirtualProperty> { ["Channels"] = Dictionary() });

        // Assert
        Assert.Equal(new VirtualPropertyIssue("Channels", VirtualIssueField.Kind, "A virtual subject cannot have dictionaries; use an HTTP subject."), Assert.Single(issues));
    }

    [Fact]
    public void WhenADictionaryIsValid_ThenItHasNoIssue()
    {
        // Arrange
        var properties = new Dictionary<string, VirtualProperty>
        {
            ["Downstream"] = new()
            {
                Properties = new Dictionary<string, VirtualProperty>
                {
                    ["Channels"] = Dictionary(Items(
                        ("Snr", Item("$.snr")),
                        ("Power", Item("$.power") with { State = new VirtualState(), Attributes = Attributes(Valid) }),
                        ("Frequency", Item("$.frequency")),
                        ("Modulation", Item("$.modulation", VirtualDataType.Text)),
                        ("Ratio", Expression("Snr / 2"))),
                        key: "$.channelId") with { Json = "$.downstream.channels[?@.channelType == 'sc_qam']" }
                }
            }
        };

        // Act
        var issues = ValidateHttp(properties);

        // Assert
        Assert.Empty(issues);
    }

    [Fact]
    public void WhenAnItemEntryIsNotValid_ThenItsIssueHasTheStarPathAndTheOtherItemEntriesAreKept()
    {
        // Arrange
        var properties = new Dictionary<string, VirtualProperty>
        {
            ["Downstream"] = new()
            {
                Properties = new Dictionary<string, VirtualProperty>
                {
                    ["Channels"] = Dictionary(Items(("Snr", Item(dataType: null)), ("Power", Item("$.power"))))
                }
            }
        };

        // Act
        var issues = VirtualPropertyValidator.Validate(new VirtualEntries(properties, HttpRules), null, null, out var rejected);

        // Assert
        Assert.Equal(new VirtualPropertyIssue("Downstream/Channels[*]/Snr", VirtualIssueField.DataType, "A data type is required."), Assert.Single(issues));
        Assert.Equal(["Downstream/Channels[*]/Snr"], rejected);
    }

    [Fact]
    public void WhenItemExpressionsReadEachOtherInACycle_ThenBothAreReported()
    {
        // Arrange
        var properties = new Dictionary<string, VirtualProperty>
        {
            ["Channels"] = Dictionary(Items(("A", Expression("./B + 1")), ("B", Expression("./A + 1"))))
        };

        // Act
        var issues = ValidateHttp(properties);

        // Assert
        Assert.Equal(["Channels[*]/A", "Channels[*]/B"], issues.Select(issue => issue.Path).Order());
        Assert.All(issues, issue => Assert.StartsWith("The entry reads itself", issue.Message));
    }

    [Fact]
    public void WhenAnItemExpressionReadsTheSubjectThatHoldsTheDictionary_ThenItHasNoIssue()
    {
        // Arrange
        var properties = new Dictionary<string, VirtualProperty>
        {
            ["Offset"] = Expression("1"),
            ["Channels"] = Dictionary(Items(("Snr", Item()), ("Shifted", Expression("../Offset + 1"))))
        };

        // Act
        var issues = ValidateHttp(properties);

        // Assert
        Assert.Empty(issues);
    }

    [Fact]
    public void WhenAnEntryReadsAChildOfADictionaryWhoseItemExpressionReadsIt_ThenBothAreACycle()
    {
        // Arrange
        var properties = new Dictionary<string, VirtualProperty>
        {
            ["Total"] = Expression("./Downstream/Channels[1]/Double"),
            ["Downstream"] = new()
            {
                Properties = new Dictionary<string, VirtualProperty>
                {
                    ["Channels"] = Dictionary(Items(("Snr", Item()), ("Double", Expression("../../Total * 2"))))
                }
            }
        };

        // Act
        var issues = ValidateHttp(properties);

        // Assert
        Assert.Equal(["Downstream/Channels[*]/Double", "Total"], issues.Select(issue => issue.Path).Order());
        Assert.All(issues, issue => Assert.StartsWith("The entry reads itself", issue.Message));
    }

    [Fact]
    public void WhenASubjectInACollectionReadsAChildOfItsDictionaryWhoseItemExpressionReadsIt_ThenBothAreACycle()
    {
        // Arrange
        var properties = new Dictionary<string, VirtualProperty>
        {
            ["Total"] = Expression("/Items[0]/Channels[1]/Double"),
            ["Channels"] = Dictionary(Items(("Snr", Item()), ("Double", Expression("../Total * 2"))))
        };

        // Act
        var issues = VirtualPropertyValidator.Validate(new VirtualEntries(properties, HttpRules), "/Items[0]", null, out _);

        // Assert
        Assert.Equal(["Channels[*]/Double", "Total"], issues.Select(issue => issue.Path).Order());
        Assert.All(issues, issue => Assert.StartsWith("The entry reads itself", issue.Message));
    }

    [Fact]
    public void WhenAnEntryReadsAChildOfADictionaryWithoutACycle_ThenItHasNoIssue()
    {
        // Arrange
        var properties = new Dictionary<string, VirtualProperty>
        {
            ["Total"] = Expression("./Channels[1]/Double + 1"),
            ["Channels"] = Dictionary(Items(("Snr", Item()), ("Double", Expression("./Snr * 2"))))
        };

        // Act
        var issues = ValidateHttp(properties);

        // Assert
        Assert.Empty(issues);
    }

    [Fact]
    public void WhenAChainReadsThroughAChildOfADictionary_ThenTheItemEntryCountsInItsLength()
    {
        // Arrange
        // E0 reads through E1 to E64 and the item entry A of the child: 65 entries.
        var properties = Enumerable.Range(0, 65)
            .ToDictionary(index => $"E{index}", index => Expression(index == 64 ? "./Channels[1]/A" : $"E{index + 1} + 1"));
        properties["Channels"] = Dictionary(Items(("Snr", Item()), ("A", Expression("1"))));

        // Act
        var issues = ValidateHttp(properties);

        // Assert
        Assert.Equal(new VirtualPropertyIssue("E0", VirtualIssueField.Value, "The entry reads through more than 64 other entries in a row."), Assert.Single(issues));
    }

    [Fact]
    public void WhenAnHttpSubjectHasAnIntegral_ThenItIsAnIssue()
    {
        // Arrange
        var integral = new VirtualProperty { Integral = "Power", DataType = VirtualDataType.Number, State = new VirtualState() };

        // Act
        var issues = ValidateHttp(new Dictionary<string, VirtualProperty> { ["Power"] = Json(), ["Energy"] = integral });

        // Assert
        Assert.Equal(new VirtualPropertyIssue("Energy", VirtualIssueField.Kind, "Only a virtual subject can have integrals."), Assert.Single(issues));
    }

    [Fact]
    public void WhenAnItemEntryIsAnIntegral_ThenItIsAnIssue()
    {
        // Arrange
        var integral = new VirtualProperty { Integral = "./Snr", DataType = VirtualDataType.Number, State = new VirtualState() };

        // Act
        var issues = ValidateHttp(new Dictionary<string, VirtualProperty> { ["Channels"] = Dictionary(Items(("Snr", Item()), ("Total", integral))) });

        // Assert
        Assert.Equal(
            new VirtualPropertyIssue("Channels[*]/Total", VirtualIssueField.Kind, "An item entry is a JSON entry without a source or an expression."),
            Assert.Single(issues));
    }
}
