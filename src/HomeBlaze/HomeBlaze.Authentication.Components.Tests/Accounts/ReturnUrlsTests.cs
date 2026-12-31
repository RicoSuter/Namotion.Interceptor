using HomeBlaze.Authentication.Components.Accounts;
using Xunit;

namespace HomeBlaze.Authentication.Components.Tests.Accounts;

public class ReturnUrlsTests
{
    [Theory]
    [InlineData("/pages/Dashboard.md", "/pages/Dashboard.md")]
    [InlineData("/pages/Dashboard.md?tab=1#top", "/pages/Dashboard.md?tab=1#top")]
    [InlineData("/", "/")]
    [InlineData("https://evil.example/", "/")]
    [InlineData("//evil.example/", "/")]
    [InlineData("/\\evil.example/", "/")]
    [InlineData("\\\\evil.example/", "/")]
    [InlineData("/\t/evil.example/", "/")]
    [InlineData("pages/Dashboard.md", "/")]
    [InlineData("", "/")]
    [InlineData(null, "/")]
    public void WhenAReturnUrlIsChecked_ThenOnlyLocalPathsAreKept(string? returnUrl, string expected)
    {
        // Act
        var safe = ReturnUrls.GetSafe(returnUrl);

        // Assert
        Assert.Equal(expected, safe);
    }
}
