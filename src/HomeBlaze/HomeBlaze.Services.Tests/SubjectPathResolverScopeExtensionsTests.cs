using HomeBlaze.Abstractions;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components.Tests.Access;
using HomeBlaze.Services.Tests.Models;
using Namotion.Interceptor.Registry;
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
    [InlineData("/Device", "/Device")]
    [InlineData("./Block", "/Scope/Block")]
    [InlineData("", "/Scope")]
    [InlineData("../Device", "/Device")]
    [InlineData("..", "/")]
    [InlineData("block", "/Scope/Block")]
    [InlineData("Block", "/Scope/Block")]
    public void WhenAPathIsResolvedFromInsideAScope_ThenItStartsAtTheScope(string path, string expected)
    {
        // Arrange
        var host = CreateGraph();

        // Act
        var resolved = Resolver.ResolveScopedSubject(path, PathStyle.Canonical, host.Scope!.Block!, FixedPermissions.Unrestricted);

        // Assert
        Assert.NotNull(resolved);
        Assert.Same(Resolver.ResolveSubject(expected, PathStyle.Canonical, relativeTo: null, FixedPermissions.Unrestricted), resolved);
    }

    [Theory]
    [InlineData("../Device")]
    [InlineData("..")]
    public void WhenAParentStepLeavesASubjectWithTwoParents_ThenNothingIsResolved(string path)
    {
        // Arrange
        var host = CreateGraph();
        host.OtherScope = host.Scope;

        // Act
        var resolved = Resolver.ResolveScopedSubject(path, PathStyle.Canonical, host.Scope!.Block!, FixedPermissions.Unrestricted);

        // Assert
        Assert.Null(resolved);
    }

    [Fact]
    public void WhenAParentStepGoesUpThroughAMemberTheViewerMayNotRead_ThenNothingIsResolved()
    {
        // Arrange
        var host = CreateGraph();
        var permissions = new TestUserPermissions { CannotRead = { host.TryGetRegisteredProperty(nameof(TestPathScopeHost.Scope))! } };

        // Act
        var resolved = Resolver.ResolveScopedSubject("../Device", PathStyle.Canonical, host.Scope!.Block!, permissions);
        var unrestricted = Resolver.ResolveScopedSubject("../Device", PathStyle.Canonical, host.Scope!.Block!, FixedPermissions.Unrestricted);

        // Assert
        Assert.Null(resolved);
        Assert.Same(host.Device, unrestricted);
    }

    [Fact]
    public void WhenAParentStepLeadsToASubjectTheViewerMayNotSee_ThenNothingIsResolved()
    {
        // Arrange
        var host = CreateGraph();
        var permissions = new TestUserPermissions { NotReadable = { host } };

        // Act
        var parent = Resolver.ResolveScopedSubject("..", PathStyle.Canonical, host.Scope!.Block!, permissions);
        var throughParent = Resolver.ResolveScopedSubject("../Device", PathStyle.Canonical, host.Scope!.Block!, permissions);

        // Assert
        Assert.Null(parent);
        Assert.Null(throughParent);
    }
}
