using HomeBlaze.Abstractions;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Services.Navigation;
using HomeBlaze.Services.Tests.Models;
using Xunit;

namespace HomeBlaze.Services.Tests.Navigation;

public class UrlPathsTests : SubjectPathResolverTestBase
{
    [Theory]
    [InlineData("pages/Folder/Motor", "pages", "Folder/Motor")]
    [InlineData("pages/A%20%2541/Motor?mode=edit#top", "pages", "A%20%2541/Motor")]
    [InlineData("browser/Folder/", "browser", "Folder")]
    [InlineData("browser", "browser", "")]
    [InlineData("browser?property=Name", "browser", "")]
    [InlineData("browsers/Folder", "browser", null)]
    [InlineData("pages/Folder", "browser", null)]
    [InlineData("example/Folder", "browser", null)]
    [InlineData("Browser/Folder", "browser", "Folder")]
    public void WhenAUrlIsRead_ThenThePathBelowThePrefixKeepsItsEscapes(string baseRelativeUrl, string prefix, string? expected)
    {
        // Act
        var path = UrlPaths.GetEscapedPathBelow(baseRelativeUrl, prefix);

        // Assert
        Assert.Equal(expected, path);
    }

    [Theory]
    [InlineData("Appearing %41 Folder")]
    [InlineData("Folder/With/Slashes")]
    [InlineData("Küche 1")]
    public void WhenTheKeyHoldsAnEscapeSequenceASlashOrUnicode_ThenThePathOfItsUrlResolvesToIt(string key)
    {
        // Arrange
        var subject = new TestContainerWithChildren { Name = "Target" };
        RootManager.Root = new TestContainerWithChildren(Context) { Children = new() { [key] = subject } };

        // Act
        var path = UrlPaths.GetEscapedPathBelow($"pages/{Uri.EscapeDataString(key)}", "pages");
        var resolved = Resolver.ResolveSubject(path!, PathStyle.Route, relativeTo: null, FixedPermissions.Unrestricted);

        // Assert
        Assert.Same(subject, resolved);
    }
}
