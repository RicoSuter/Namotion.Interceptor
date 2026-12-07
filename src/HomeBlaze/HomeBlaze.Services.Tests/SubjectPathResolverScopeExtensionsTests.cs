using HomeBlaze.Abstractions;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Services.Tests.Models;
using Namotion.Interceptor.Tracking;

namespace HomeBlaze.Services.Tests;

public class SubjectPathResolverScopeExtensionsTests : SubjectPathResolverTestBase
{
    // The scope of a subject is found through its parents.
    public SubjectPathResolverScopeExtensionsTests() => Context.WithParents();

    // The root holds /Scope, a path scope with /Scope/Block, and /Device.
    private TestPathScopeHost CreateGraph()
    {
        var host = new TestPathScopeHost(Context)
        {
            Scope = new TestPathScope(Context) { Block = new TestContainer(Context) { Name = "Block" } },
            Device = new TestContainer(Context) { Name = "Device" }
        };
        RootManager.Root = host;
        return host;
    }

    [Theory]
    [InlineData("/Device/Name", "/Device/Name")]
    [InlineData("./Block/Name", "/Scope/Block/Name")]
    [InlineData("", "/Scope")]
    [InlineData("../Device/Name", "/Device/Name")]
    [InlineData("..", "/")]
    [InlineData("block/Child", "/Scope/Block/Child")]
    [InlineData("block", "/Scope/Block")]
    [InlineData("Block/Name", "/Scope/Block/Name")]
    public void WhenAPathIsSpelledFromInsideAScope_ThenItsAbsolutePathStartsAtTheScope(string path, string expected)
    {
        // Arrange
        var host = CreateGraph();

        // Act
        var absolutePath = Resolver.GetScopedAbsolutePath(path, PathStyle.Canonical, host.Scope!.Block!);

        // Assert
        Assert.Equal(expected, absolutePath);
    }

    [Fact]
    public void WhenAParentStepLeavesASubjectWithTwoParents_ThenNoAbsolutePathIsSpelled()
    {
        // Arrange
        var host = CreateGraph();
        host.OtherScope = host.Scope;

        // Act
        var absolutePath = Resolver.GetScopedAbsolutePath("../Device/Name", PathStyle.Canonical, host.Scope!.Block!);

        // Assert
        Assert.Null(absolutePath);
    }

    [Theory]
    [InlineData("Child/Name", "/Device/Child/Name")]
    [InlineData("./Child", "/Device/Child")]
    [InlineData("", "/Device")]
    [InlineData("block", "/Device/block")]
    public void WhenAPathIsSpelledWithoutAScope_ThenItsAbsolutePathStartsAtTheSubject(string path, string expected)
    {
        // Arrange
        var host = CreateGraph();

        // Act
        var absolutePath = Resolver.GetScopedAbsolutePath(path, PathStyle.Canonical, host.Device!);

        // Assert
        Assert.Equal(expected, absolutePath);
    }

    [Theory]
    [InlineData("/Device", false)]
    [InlineData("./Block", false)]
    [InlineData("", false)]
    [InlineData("../Device", false)]
    [InlineData("..", false)]
    [InlineData("../Scope/Block", false)]
    [InlineData("block", false)]
    [InlineData("Block", false)]
    [InlineData("../Device", true)]
    [InlineData("..", true)]
    public void WhenAScopedPathIsSpelledAndResolved_ThenTheSpelledPathResolvesToTheSameSubject(string path, bool scopeHasTwoParents)
    {
        // Arrange
        var host = CreateGraph();
        if (scopeHasTwoParents)
        {
            host.OtherScope = host.Scope;
        }

        var from = host.Scope!.Block!;

        // Act
        var resolved = Resolver.ResolveScopedSubject(path, PathStyle.Canonical, from, FixedPermissions.Unrestricted);
        var absolutePath = Resolver.GetScopedAbsolutePath(path, PathStyle.Canonical, from);
        var resolvedFromSpelling = absolutePath is null ? null : Resolver.ResolveSubject(absolutePath, PathStyle.Canonical, relativeTo: null, FixedPermissions.Unrestricted);

        // Assert
        Assert.Same(resolved, resolvedFromSpelling);
        Assert.Equal(scopeHasTwoParents, resolved is null);
    }
}
