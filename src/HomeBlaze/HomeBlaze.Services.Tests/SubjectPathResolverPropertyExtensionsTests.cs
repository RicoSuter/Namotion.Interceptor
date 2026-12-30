using HomeBlaze.Abstractions;
using HomeBlaze.Services.Tests.Models;

namespace HomeBlaze.Services.Tests;

public class SubjectPathResolverPropertyExtensionsTests : SubjectPathResolverTestBase
{
    [Theory]
    [InlineData("/Name", "Root")]
    [InlineData("/Child/Name", "Child")]
    [InlineData("Name", "Child")]
    [InlineData("../Name", "Root")]
    public void WhenAPathLeadsToAProperty_ThenItIsResolved(string path, string expectedValue)
    {
        // Arrange
        var (_, child) = CreateGraph();
        ISubjectPathResolver resolver = Resolver;

        // Act
        var property = resolver.ResolveProperty(path, PathStyle.Canonical, child);

        // Assert
        Assert.Equal(expectedValue, property?.GetValue());
    }

    [Theory]
    [InlineData("Name", "Root")]
    [InlineData("Child/Name", "Child")]
    [InlineData("./Child/Name", "Child")]
    public void WhenARelativePathHasNoBase_ThenItStartsAtTheRoot(string path, string expectedValue)
    {
        // Arrange
        CreateGraph();
        ISubjectPathResolver resolver = Resolver;

        // Act
        var property = resolver.ResolveProperty(path, PathStyle.Canonical);

        // Assert
        Assert.Equal(expectedValue, property?.GetValue());
    }

    [Theory]
    [InlineData("")]
    [InlineData("/")]
    [InlineData("/Child/")]
    [InlineData("/Missing/Name")]
    [InlineData("/Child/Missing")]
    [InlineData("./Name")]
    public void WhenAPathLeadsToNoProperty_ThenNullIsResolved(string path)
    {
        // Arrange
        CreateGraph();
        ISubjectPathResolver resolver = Resolver;

        // Act
        var property = resolver.ResolveProperty(path, PathStyle.Canonical);

        // Assert
        Assert.Null(property);
    }

    private (TestContainer Root, TestContainer Child) CreateGraph()
    {
        var child = new TestContainer(Context) { Name = "Child" };
        var root = new TestContainer(Context) { Name = "Root", Child = child };
        RootManager.Root = root;
        return (root, child);
    }
}
