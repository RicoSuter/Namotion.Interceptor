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
