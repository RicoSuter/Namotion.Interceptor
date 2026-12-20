using System.Collections.Immutable;
using HomeBlaze.Virtual.Json;
using HomeBlaze.Virtual.Model;
using HomeBlaze.Virtual.Validation;

namespace HomeBlaze.Virtual.Tests;

public class VirtualPropertyValidatorTests
{
    private static readonly VirtualProperty Valid = new() { Expression = "1", DataType = VirtualDataType.Number };

    private static VirtualEntries Entries(IReadOnlyDictionary<string, VirtualProperty>? properties) => new(properties, VirtualSubject.EntryRules);

    private static ImmutableArray<VirtualPropertyIssue> Validate(
        IReadOnlyDictionary<string, VirtualProperty>? properties, string? ownPath = null, IReadOnlyDictionary<string, VirtualEntries>? otherSubjects = null) =>
        VirtualPropertyValidator.Validate(Entries(properties), ownPath, otherSubjects);

    private static VirtualProperty Expression(string text) => new() { Expression = text, DataType = VirtualDataType.Number };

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
        Assert.Equal(new VirtualPropertyIssue(path, "An entry has exactly one of expression, path, integral, json or properties."), Assert.Single(issues));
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
        { new() { Expression = "1", Path = "/x/y", DataType = VirtualDataType.Number }, "An entry has exactly one of expression, path, integral, json or properties." },
        { new() { Expression = "1", Integral = "1", DataType = VirtualDataType.Number }, "An entry has exactly one of expression, path, integral, json or properties." },
        { new() { Integral = "Power", DataType = VirtualDataType.Text, State = new VirtualState() }, "An integral needs the data type Number." },
        { new() { Integral = "Power", DataType = VirtualDataType.Number }, "An integral needs state, as it continues from its recorded history." },
        { new() { Integral = " ", DataType = VirtualDataType.Number, State = new VirtualState() }, "An expression is required." },
        {
            new() { Integral = "Power", DataType = VirtualDataType.Number, State = new VirtualState(),
                Attributes = new Dictionary<string, VirtualProperty> { ["IntegralSource"] = Valid } },
            "The attribute name IntegralSource is taken by the integral."
        },
        { new() { Expression = "1" }, "A data type is required." },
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
        var issues = VirtualPropertyValidator.Validate(entries);

        // Assert
        Assert.Equal(new VirtualPropertyIssue("Power", "The name Power is taken by a property of the device."), Assert.Single(issues));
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
        Assert.Equal(new VirtualPropertyIssue("Owner@Total", "An attribute cannot be an integral."), Assert.Single(issues));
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

    private static readonly VirtualEntryRules HttpRules = new("HTTP subject", ["Title"], ["Meter", "Grid"]);

    private static ImmutableArray<VirtualPropertyIssue> ValidateHttp(IReadOnlyDictionary<string, VirtualProperty> properties) =>
        VirtualPropertyValidator.Validate(new VirtualEntries(properties, HttpRules));

    private static VirtualProperty Json(string query = "power", string? source = "Meter", VirtualDataType dataType = VirtualDataType.Number) =>
        new() { Json = query, Source = source, DataType = dataType };

    [Fact]
    public void WhenAJsonEntryIsInAnHttpSubject_ThenThereIsNoIssue()
    {
        // Act
        var issues = ValidateHttp(new Dictionary<string, VirtualProperty>
        {
            ["Power"] = Json() with { Attributes = new Dictionary<string, VirtualProperty> { ["Maximum"] = Valid } },
            ["Nested"] = new() { Properties = new Dictionary<string, VirtualProperty> { ["Grid"] = Json("grid.w", "Grid") } }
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
        { Json() with { Expression = "1" }, "An entry has exactly one of expression, path, integral, json or properties." },
        { Json() with { DataType = null }, "A data type is required." },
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
        var issues = VirtualPropertyValidator.Validate(entries);

        // Assert
        Assert.Equal("There is no source named Meter.", Assert.Single(issues).Message);
    }

    [Fact]
    public void WhenTheQueryDoesNotParse_ThenTheIssueHasTheMessageOfTheParser()
    {
        // Arrange
        JsonQuery.TryParse("a[", out _, out var expected);

        // Act
        var issues = ValidateHttp(new Dictionary<string, VirtualProperty> { ["A"] = Json("a[") });

        // Assert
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
}
