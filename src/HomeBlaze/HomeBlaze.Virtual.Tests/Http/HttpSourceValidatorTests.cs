using HomeBlaze.Virtual.Model;
using HomeBlaze.Virtual.Validation;

namespace HomeBlaze.Virtual.Tests.Http;

public class HttpSourceValidatorTests
{
    private static IReadOnlyDictionary<string, HttpSource> Sources(string name, HttpSource source) =>
        new Dictionary<string, HttpSource> { [name] = source };

    [Fact]
    public void WhenThereAreNoSources_ThenThereIsNoIssue()
    {
        // Act & Assert
        Assert.Empty(HttpSourceValidator.Validate(null));
    }

    [Theory]
    [InlineData("http://meter.local/status")]
    [InlineData("https://meter.local:8443/status?x=1")]
    [InlineData(" http://meter.local/status ")]
    public void WhenTheSourceIsValid_ThenThereIsNoIssue(string url)
    {
        // Act
        var issues = HttpSourceValidator.Validate(Sources("Meter", new HttpSource { Url = url, Interval = TimeSpan.FromSeconds(1) }));

        // Assert
        Assert.Empty(issues);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("/status")]
    [InlineData("meter.local/status")]
    [InlineData("ftp://h/")]
    [InlineData("//host/x")]
    [InlineData("http://")]
    [InlineData("http://user:secret@h/")]
    public void WhenTheUrlIsNotUsable_ThenItIsAnIssueOfTheSourceWithoutTheUrl(string? url)
    {
        // Act
        var issues = HttpSourceValidator.Validate(Sources("Meter", new HttpSource { Url = url }));

        // Assert
        var issue = Assert.Single(issues);
        Assert.Equal("Meter", issue.Path);
        Assert.False(string.IsNullOrEmpty(issue.Message));
        Assert.DoesNotContain("secret", issue.Message);
        if (url is { Length: > 0 })
        {
            Assert.DoesNotContain(url, issue.Message);
        }
    }

    [Fact]
    public void WhenTheIntervalIsBelowOneSecond_ThenItIsAnIssue()
    {
        // Act
        var issues = HttpSourceValidator.Validate(Sources("Meter", new HttpSource { Url = "http://h/", Interval = TimeSpan.FromSeconds(0.5) }));

        // Assert
        Assert.Equal(new VirtualPropertyIssue("Meter", "The interval must be at least 1 second."), Assert.Single(issues));
    }

    [Fact]
    public void WhenTheIntervalIsAboveThirtyDays_ThenItIsAnIssue()
    {
        // Act
        var issues = HttpSourceValidator.Validate(Sources("Meter", new HttpSource { Url = "http://h/", Interval = TimeSpan.FromDays(30) + TimeSpan.FromTicks(1) }));

        // Assert
        Assert.Equal(new VirtualPropertyIssue("Meter", "The interval must be at most 30 days."), Assert.Single(issues));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(30)]
    public void WhenTheIntervalIsLeftOutOrTheLongest_ThenThereIsNoIssue(int? days)
    {
        // Act
        var issues = HttpSourceValidator.Validate(Sources("Meter", new HttpSource { Url = "http://h/", Interval = days is { } value ? TimeSpan.FromDays(value) : null }));

        // Assert
        Assert.Empty(issues);
    }

    [Fact]
    public void WhenTwoNamesDifferInCaseOnly_ThenBothSourcesAreValid()
    {
        // Act
        var issues = HttpSourceValidator.Validate(new Dictionary<string, HttpSource>
        {
            ["Meter"] = new() { Url = "http://h/1" },
            ["meter"] = new() { Url = "http://h/2" }
        });

        // Assert
        Assert.Empty(issues);
    }

    [Theory]
    [InlineData("Meter", "http://h/", null)]
    [InlineData("My meter", "http://h/", "A name has letters, digits and underscores only and does not start with a digit.")]
    [InlineData("Meter", "ftp://h/", "The URL must be an absolute http or https URL.")]
    public void WhenOneSourceIsValidated_ThenItsIssueIsReturned(string name, string url, string? expected)
    {
        // Act
        var issue = HttpSourceValidator.Validate(name, new HttpSource { Url = url });

        // Assert
        Assert.Equal(expected, issue);
    }

    [Fact]
    public void WhenOneSourceIsNull_ThenItNeedsAUrl()
    {
        // Act
        var issue = HttpSourceValidator.Validate("Meter", null);

        // Assert
        Assert.Equal("The URL must be an absolute http or https URL.", issue);
    }

    [Fact]
    public void WhenTheNameIsNoIdentifier_ThenItIsAnIssue()
    {
        // Act
        var issues = HttpSourceValidator.Validate(Sources("My meter", new HttpSource { Url = "http://h/" }));

        // Assert
        Assert.Equal(
            new VirtualPropertyIssue("My meter", "A name has letters, digits and underscores only and does not start with a digit."),
            Assert.Single(issues));
    }
}
