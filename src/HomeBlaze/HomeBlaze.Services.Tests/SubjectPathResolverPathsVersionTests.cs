using HomeBlaze.Abstractions;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Services.Tests.Models;
using Namotion.Interceptor.Registry;

namespace HomeBlaze.Services.Tests;

/// <summary>
/// Tests for the version that tells a component of SubjectPathResolver that a path may lead somewhere else.
/// </summary>
public class SubjectPathResolverPathsVersionTests : SubjectPathResolverTestBase
{
    [Fact]
    public void WhenSubjectIsAttachedToTheGraph_ThenPathsVersionChanges()
    {
        // Arrange
        var root = new TestContainer(Context) { Name = "Root" };
        RootManager.Root = root;
        var before = Resolver.PathsVersion;

        // Act
        root.Child = new TestContainer(Context) { Name = "Child" };

        // Assert
        Assert.NotEqual(before, Resolver.PathsVersion);
    }

    [Fact]
    public void WhenSubjectIsDetachedFromTheGraph_ThenPathsVersionChanges()
    {
        // Arrange
        var root = new TestContainer(Context) { Name = "Root", Child = new TestContainer(Context) { Name = "Child" } };
        RootManager.Root = root;
        var before = Resolver.PathsVersion;

        // Act
        root.Child = null;

        // Assert
        Assert.NotEqual(before, Resolver.PathsVersion);
    }

    [Fact]
    public void WhenEntryOfADictionaryIsReplaced_ThenPathsVersionChanges()
    {
        // Arrange
        var root = new TestContainer(Context) { Name = "Root" };
        root.Children = new Dictionary<string, TestContainer> { ["device"] = new(Context) { Name = "Original" } };
        RootManager.Root = root;
        var before = Resolver.PathsVersion;

        // Act
        root.Children = new Dictionary<string, TestContainer> { ["device"] = new(Context) { Name = "Replacement" } };

        // Assert
        Assert.NotEqual(before, Resolver.PathsVersion);
    }

    [Fact]
    public void WhenDictionaryIsReassignedWithTheSameEntries_ThenPathsVersionStaysTheSame()
    {
        // Arrange
        var device = new TestContainer(Context) { Name = "Device" };
        var root = new TestContainer(Context) { Name = "Root" };
        root.Children = new Dictionary<string, TestContainer> { ["device"] = device };
        RootManager.Root = root;
        var before = Resolver.PathsVersion;

        // Act
        root.Children = new Dictionary<string, TestContainer> { ["device"] = device };

        // Assert
        Assert.Equal(before, Resolver.PathsVersion);
    }

    [Fact]
    public void WhenValueOfAPropertyChanges_ThenPathsVersionStaysTheSame()
    {
        // Arrange
        var child = new TestContainer(Context) { Name = "Child" };
        var root = new TestContainer(Context) { Name = "Root", Child = child };
        RootManager.Root = root;
        var before = Resolver.PathsVersion;

        // Act
        root.Name = "Renamed root";
        child.Name = "Renamed child";

        // Assert
        Assert.Equal(before, Resolver.PathsVersion);
    }

    [Fact]
    public void WhenPathsVersionHasChanged_ThenACachedPathResolvesToItsNewTarget()
    {
        // Arrange: the path leads nowhere yet, which the resolver caches.
        var child = new TestContainer(Context) { Name = "Child" };
        var root = new TestContainer(Context) { Name = "Root" };
        RootManager.Root = root;
        Assert.Null(Resolver.ResolveSubject("/Child", PathStyle.Canonical, relativeTo: null, FixedPermissions.Unrestricted));
        var before = Resolver.PathsVersion;

        // Act
        root.Child = child;

        // Assert
        Assert.NotEqual(before, Resolver.PathsVersion);
        Assert.Same(child, Resolver.ResolveSubject("/Child", PathStyle.Canonical, relativeTo: null, FixedPermissions.Unrestricted));
    }

    [Fact]
    public void WhenTheNextParentOfAnAncestorThatAPathFollowsMoves_ThenPathsVersionChangesAndThePathFollowsIt()
    {
        // Arrange
        var (cycleEntry, sharedInCycle, _, root) = CreateCycleMovedUnderAnotherParent();
        Assert.Equal("/Children[B]/Child", Resolver.GetPath(cycleEntry, PathStyle.Canonical));
        var before = Resolver.PathsVersion;

        // Act
        root.Children = new Dictionary<string, TestContainer> { ["C"] = sharedInCycle };

        // Assert
        Assert.NotEqual(before, Resolver.PathsVersion);
        Assert.Equal("/Children[C]/Child", Resolver.GetPath(cycleEntry, PathStyle.Canonical));
    }

    [Fact]
    public void WhenAnAncestorInACycleGainsAParentFromTheRoot_ThenPathsVersionChangesAndTheSubjectGetsAPath()
    {
        // Arrange: the leaf is below two subjects that hold each other only.
        var first = new TestContainer(Context) { Name = "First" };
        var second = new TestContainer(Context) { Name = "Second", Child = first };
        var leaf = new TestContainer(Context) { Name = "Leaf" };
        first.Child = second;
        first.Children = new Dictionary<string, TestContainer> { ["Leaf"] = leaf };
        var root = new TestContainer(Context) { Name = "Root" };
        RootManager.Root = root;
        Assert.Null(Resolver.GetPath(leaf, PathStyle.Canonical));
        var before = Resolver.PathsVersion;

        // Act
        root.Children = new Dictionary<string, TestContainer> { ["Second"] = second };

        // Assert
        Assert.NotEqual(before, Resolver.PathsVersion);
        Assert.Equal("/Children[Second]/Child/Children[Leaf]", Resolver.GetPath(leaf, PathStyle.Canonical));
    }

    [Fact]
    public void WhenAPropertyIsAddedToASubjectAtRunTime_ThenPathsVersionChanges()
    {
        // Arrange
        var root = new TestContainer(Context) { Name = "Root" };
        RootManager.Root = root;
        var before = Resolver.PathsVersion;

        // Act
        root.TryGetRegisteredSubject()!.AddProperty("Dynamic", typeof(int), _ => 1, null);

        // Assert
        Assert.NotEqual(before, Resolver.PathsVersion);
    }
}
