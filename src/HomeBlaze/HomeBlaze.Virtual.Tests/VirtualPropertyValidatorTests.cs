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
        Assert.Equal(new VirtualPropertyIssue(path, "An entry has exactly one of expression, path, json or properties."), Assert.Single(issues));
    }

    [Theory]
    [InlineData("1abc")]
    [InlineData("a-b")]
    [InlineData("")]
    public void WhenANameIsNoIdentifier_ThenItIsAnIssue(string name)
    {
        // Act
        var issues = Validate(new Dictionary<string, VirtualProperty> { [name] = Valid });

        // Assert
        Assert.Single(issues);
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
    public void WhenAnEntryIsMalformed_ThenTheIssueSaysWhy(VirtualProperty entry, string message)
    {
        // Act
        var issues = Validate(new Dictionary<string, VirtualProperty> { ["A"] = entry });

        // Assert
        Assert.Equal(message, Assert.Single(issues).Message);
    }

    public static TheoryData<VirtualProperty, string> MalformedEntries() => new()
    {
        { new() { Expression = "1", Path = "/x/y", DataType = VirtualDataType.Number }, "An entry has exactly one of expression, path, json or properties." },
        { new() { Expression = "1" }, "A data type is required." },
        { new() { Expression = "1", DataType = (VirtualDataType)99 }, "The data type is not known." },
        { new() { Path = "/x/y", DataType = (VirtualDataType)99 }, "The data type is not known." },
        { new() { Properties = new Dictionary<string, VirtualProperty>(), DataType = VirtualDataType.Number }, "A nested subject has no data type, state or attributes." },
        { Expression(""), "An expression is required." },
        { Expression("  "), "An expression is required." }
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
        Assert.All(issues, issue => Assert.Equal("The entry reads itself through other entries.", issue.Message));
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
        Assert.Equal(new VirtualPropertyIssue("Power", "The name Power is taken by a property of the device."), Assert.Single(issues));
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
            ["WorstSnr"] = Json("$.channels[?@.locked == true].snr") with { Aggregate = VirtualAggregate.Min },
            ["Modulation"] = Json("$.channels[*].modulation", dataType: VirtualDataType.Text) with { Aggregate = VirtualAggregate.First }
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
        Assert.Equal(new VirtualPropertyIssue("Power", "A virtual subject cannot read JSON; use an HTTP subject."), Assert.Single(issues));
    }

    public static TheoryData<VirtualProperty, string> MalformedJsonEntries() => new()
    {
        { Json(source: null), "A JSON entry needs a source." },
        { Json(source: " "), "A JSON entry needs a source." },
        { Json(source: "Unknown"), "There is no source named Unknown." },
        { Json(source: "meter"), "There is no source named meter." },
        { Valid with { Source = "Meter" }, "Only a JSON entry has a source." },
        { new() { Source = "Meter", Properties = new Dictionary<string, VirtualProperty>() }, "Only a JSON entry has a source." },
        { Json() with { Expression = "1" }, "An entry has exactly one of expression, path, json or properties." },
        { Json() with { DataType = null }, "A data type is required." },
        { Json() with { DataType = (VirtualDataType)99 }, "The data type is not known." },
        { Json(" "), "The query is empty." }
    };

    [Theory]
    [MemberData(nameof(MalformedJsonEntries))]
    public void WhenAJsonEntryIsMalformed_ThenTheIssueSaysWhy(VirtualProperty entry, string message)
    {
        // Act
        var issues = ValidateHttp(new Dictionary<string, VirtualProperty> { ["A"] = entry });

        // Assert
        Assert.Equal(message, Assert.Single(issues).Message);
    }

    [Fact]
    public void WhenThereAreNoSources_ThenAJsonEntryIsAnIssue()
    {
        // Arrange
        var entries = new VirtualEntries(new Dictionary<string, VirtualProperty> { ["A"] = Json() }, HttpRules with { SourceNames = [] });

        // Act
        var issues = VirtualPropertyValidator.Validate(entries, null, null, out _);

        // Assert
        Assert.Equal("There is no source named Meter.", Assert.Single(issues).Message);
    }

    [Fact]
    public void WhenTheQueryDoesNotParse_ThenTheIssueHasTheMessageOfTheParser()
    {
        // Arrange
        JsonQuery.TryParse("$..power", null, out _, out var expected);

        // Act
        var issues = ValidateHttp(new Dictionary<string, VirtualProperty> { ["A"] = Json("$..power") });

        // Assert
        Assert.NotNull(expected);
        Assert.Equal(expected, Assert.Single(issues).Message);
    }

    [Fact]
    public void WhenAJsonEntryIsAnAttribute_ThenItIsAnIssueAtItsPath()
    {
        // Act
        var issues = ValidateHttp(new Dictionary<string, VirtualProperty>
        {
            ["A"] = Json() with { Attributes = new Dictionary<string, VirtualProperty> { ["Max"] = Json() } }
        });

        // Assert
        Assert.Equal(new VirtualPropertyIssue("A@Max", "An attribute cannot be a JSON entry."), Assert.Single(issues));
    }

    [Fact]
    public void WhenAnExpressionReadsAJsonEntry_ThenItIsNoCycle()
    {
        // Act
        var issues = ValidateHttp(new Dictionary<string, VirtualProperty>
        {
            ["Power"] = Json(),
            ["Double"] = Expression("Power * 2"),
        });

        // Assert
        Assert.Empty(issues);
    }

    [Theory]
    [InlineData("expression")]
    [InlineData("path")]
    [InlineData("properties")]
    public void WhenAnAggregateIsOnAnExpression_ThenTheEntryIsRejected(string kind)
    {
        // Arrange
        VirtualProperty entry = kind switch
        {
            "expression" => Valid,
            "path" => new() { Path = "/Meter/Power", DataType = VirtualDataType.Number },
            _ => new() { Properties = new Dictionary<string, VirtualProperty>() }
        };

        // Act
        var issues = ValidateHttp(new Dictionary<string, VirtualProperty> { ["A"] = entry with { Aggregate = VirtualAggregate.Sum } });

        // Assert
        Assert.Equal(new VirtualPropertyIssue("A", "Only a JSON entry has an aggregate."), Assert.Single(issues));
    }

    [Theory]
    [InlineData(VirtualDataType.Text)]
    [InlineData(VirtualDataType.Boolean)]
    public void WhenCountHasTheDataTypeText_ThenTheEntryIsRejected(VirtualDataType dataType)
    {
        // Act
        var issues = ValidateHttp(new Dictionary<string, VirtualProperty>
        {
            ["A"] = Json("$.channels[*]", dataType: dataType) with { Aggregate = VirtualAggregate.Count }
        });

        // Assert
        Assert.Equal(new VirtualPropertyIssue("A", "The aggregate Count needs the data type Number."), Assert.Single(issues));
    }

    [Theory]
    [InlineData("$.power")]
    [InlineData("$.channels[0].snr")]
    [InlineData("$['switch:0'].apower")]
    public void WhenAnAggregateHasASingularQuery_ThenTheEntryIsRejected(string query)
    {
        // Act
        var issues = ValidateHttp(new Dictionary<string, VirtualProperty> { ["A"] = Json(query) with { Aggregate = VirtualAggregate.Max } });

        // Assert
        Assert.Equal(
            new VirtualPropertyIssue("A", "The aggregate needs a query that selects several values, such as $.channels[*].power."),
            Assert.Single(issues));
    }

    [Fact]
    public void WhenTheAggregateIsNotKnown_ThenTheEntryIsRejected()
    {
        // Arrange
        JsonQuery.TryParse("$.channels[*]", (VirtualAggregate)99, out _, out var expected);

        // Act
        var issues = ValidateHttp(new Dictionary<string, VirtualProperty>
        {
            ["A"] = Json("$.channels[*]") with { Aggregate = (VirtualAggregate)99 }
        });

        // Assert
        Assert.NotNull(expected);
        Assert.Equal(new VirtualPropertyIssue("A", expected), Assert.Single(issues));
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

    public static TheoryData<VirtualProperty, string, string> InvalidDictionaries() => new()
    {
        { Dictionary() with { Source = null }, "Channels", "A JSON entry needs a source." },
        { Dictionary(source: "Unknown"), "Channels", "There is no source named Unknown." },
        { Dictionary() with { Json = null }, "Channels", "A dictionary needs a json query." },
        { Dictionary() with { DataType = VirtualDataType.Number }, "Channels", "A dictionary has no data type, state or attributes." },
        { Dictionary() with { State = new VirtualState() }, "Channels", "A dictionary has no data type, state or attributes." },
        { Dictionary() with { Attributes = Attributes(Valid) }, "Channels", "A dictionary has no data type, state or attributes." },
        { Dictionary() with { Expression = "1" }, "Channels", "An entry has exactly one of expression, path, json or properties." },
        { Dictionary() with { Json = "$[" }, "Channels", ParseError("$[") },
        { Dictionary() with { Json = " " }, "Channels", "The query is empty." },
        { Dictionary(key: "$["), "Channels", "Key: " + ParseError("$[") },
        { Dictionary(items: Items()), "Channels", "A dictionary needs at least one item entry." },
        { Json() with { Key = "$.id" }, "Channels", "Only a dictionary has a key." },
        { Valid with { Key = "$.id" }, "Channels", "Only a dictionary has a key." },
        { Dictionary(Items(("Snr", Item() with { Source = "Meter" }))), "Channels[*]/Snr", "An item entry has no source, as it queries the item." },
        { Dictionary(Items(("Snr", Item() with { Path = "/A" }))), "Channels[*]/Snr", ItemMessage },
        { Dictionary(Items(("Snr", new VirtualProperty { Path = "/A", DataType = VirtualDataType.Number }))), "Channels[*]/Snr", ItemMessage },
        { Dictionary(Items(("Snr", new VirtualProperty { Properties = new Dictionary<string, VirtualProperty>() }))), "Channels[*]/Snr", ItemMessage },
        { Dictionary(Items(("Snr", Dictionary()))), "Channels[*]/Snr", ItemMessage },
        { Dictionary(Items(("Title", Item()))), "Channels[*]/Title", "The name Title is taken by a property of the nested subject." },
        { Dictionary(Items(("Snr", Item(dataType: null)))), "Channels[*]/Snr", "A data type is required." },
        { Dictionary(Items(("Snr", Item("$[")))), "Channels[*]/Snr", ParseError("$[") },
        {
            Dictionary(Items(("Snr", Item() with { Aggregate = VirtualAggregate.Max }))), "Channels[*]/Snr",
            "The aggregate needs a query that selects several values, such as $.channels[*].power."
        },
        {
            Dictionary(Items(("Count", Item("$.errors[*]", VirtualDataType.Text) with { Aggregate = VirtualAggregate.Count }))), "Channels[*]/Count",
            "The aggregate Count needs the data type Number."
        },
        { Dictionary(Items(("Ratio", Valid with { Aggregate = VirtualAggregate.Sum }))), "Channels[*]/Ratio", "Only a JSON entry has an aggregate." },
        {
            Dictionary(Items(("Snr", Item() with { Attributes = Attributes(new VirtualProperty { Path = "/A", DataType = VirtualDataType.Number }) }))),
            "Channels[*]/Snr@Max", ItemMessage
        },
        { Dictionary(Items(("Snr", Item() with { Attributes = Attributes(Item()) }))), "Channels[*]/Snr@Max", "An attribute cannot be a JSON entry." },
        { Dictionary(Items(("Snr", Item() with { Attributes = Attributes(Dictionary()) }))), "Channels[*]/Snr@Max", "An attribute cannot be a dictionary." },
        { Valid with { Attributes = Attributes(Dictionary()) }, "Channels@Max", "An attribute cannot be a dictionary." },
        { Valid with { Attributes = Attributes(Valid with { Key = "$.id" }) }, "Channels@Max", "Only a dictionary has a key." }
    };

    [Theory]
    [MemberData(nameof(InvalidDictionaries))]
    public void WhenADictionaryIsNotValid_ThenTheIssueSaysWhy(VirtualProperty entry, string path, string message)
    {
        // Act
        var issues = ValidateHttp(new Dictionary<string, VirtualProperty> { ["Channels"] = entry });

        // Assert
        Assert.Equal(new VirtualPropertyIssue(path, message), Assert.Single(issues));
    }

    [Theory]
    [InlineData("$.channels")]
    [InlineData("$.channels[0]")]
    [InlineData("$")]
    public void WhenADictionaryQueryIsSingular_ThenTheEntryIsRejected(string query)
    {
        // Act
        var issues = ValidateHttp(new Dictionary<string, VirtualProperty> { ["Channels"] = Dictionary() with { Json = query } });

        // Assert
        Assert.Equal(
            new VirtualPropertyIssue("Channels", "A dictionary needs a query that selects its items, such as $.channels[*]."),
            Assert.Single(issues));
    }

    [Theory]
    [InlineData("$.ids[*]")]
    [InlineData("$.info.*")]
    [InlineData("$.ids[?@.a > 1]")]
    public void WhenAKeyQueryIsNotSingular_ThenTheEntryIsRejected(string key)
    {
        // Act
        var issues = ValidateHttp(new Dictionary<string, VirtualProperty> { ["Channels"] = Dictionary(key: key) });

        // Assert
        Assert.Equal(
            new VirtualPropertyIssue("Channels", "The key needs a query that selects one value, such as $.channelId."),
            Assert.Single(issues));
    }

    [Fact]
    public void WhenADictionaryHasAnAggregate_ThenTheEntryIsRejected()
    {
        // Act
        var issues = ValidateHttp(new Dictionary<string, VirtualProperty>
        {
            ["Channels"] = Dictionary() with { Aggregate = VirtualAggregate.Count }
        });

        // Assert
        Assert.Equal(new VirtualPropertyIssue("Channels", "A dictionary has no aggregate."), Assert.Single(issues));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void WhenADictionaryHasNoKey_ThenTheEntryIsRejected(string? key)
    {
        // Act
        var issues = ValidateHttp(new Dictionary<string, VirtualProperty> { ["Channels"] = Dictionary(key: key) });

        // Assert
        Assert.Equal(new VirtualPropertyIssue("Channels", "A dictionary needs a key."), Assert.Single(issues));
    }

    [Fact]
    public void WhenAnItemEntryHasAnAggregateOnAFilterOfTheItem_ThenItHasNoIssue()
    {
        // Act
        var issues = ValidateHttp(new Dictionary<string, VirtualProperty>
        {
            ["Channels"] = Dictionary(Items(
                ("Timeouts", Item("$.events[?@.code == 'T3']") with { Aggregate = VirtualAggregate.Count }),
                ("WorstSnr", Item("$.subcarriers[*].snr") with { Aggregate = VirtualAggregate.Min })))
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
        Assert.Equal(new VirtualPropertyIssue("Channels", "A virtual subject cannot have dictionaries; use an HTTP subject."), Assert.Single(issues));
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
        Assert.Equal(new VirtualPropertyIssue("Downstream/Channels[*]/Snr", "A data type is required."), Assert.Single(issues));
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
        Assert.Equal(new VirtualPropertyIssue("E0", "The entry reads through more than 64 other entries in a row."), Assert.Single(issues));
    }
}
