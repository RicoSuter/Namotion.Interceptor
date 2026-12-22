using HomeBlaze.Abstractions;
using HomeBlaze.Services.Tests.Models;
using Namotion.Interceptor;
using Namotion.Interceptor.Testing;

namespace HomeBlaze.Services.Tests;

/// <summary>
/// Tests for SubjectPathResolver.GetPath() and GetPaths() methods.
/// </summary>
public class SubjectPathResolverGetPathTests : SubjectPathResolverTestBase
{
    #region Canonical paths

    [Fact]
    public void GetPath_RootSubject_ReturnsSlash()
    {
        // Arrange
        var root = new TestContainer(Context) { Name = "Root" };
        RootManager.Root = root;

        // Act
        var path = Resolver.GetPath(root, PathStyle.Canonical);

        // Assert
        Assert.Equal("/", path);
    }

    [Fact]
    public void GetPath_DetachedSubject_ReturnsNull()
    {
        // Arrange
        var detached = new TestContainer(Context) { Name = "Detached" };
        var root = new TestContainer(Context) { Name = "Root" };
        RootManager.Root = root;

        // Act
        var path = Resolver.GetPath(detached, PathStyle.Canonical);

        // Assert
        Assert.Null(path);
    }

    [Fact]
    public void GetPath_DirectChild_ReturnsSlashPropertyName()
    {
        // Arrange
        var child = new TestContainer(Context) { Name = "Child" };
        var root = new TestContainer(Context) { Name = "Root", Child = child };
        RootManager.Root = root;

        // Act
        var path = Resolver.GetPath(child, PathStyle.Canonical);

        // Assert
        Assert.Equal("/Child", path);
    }

    [Fact]
    public void GetPath_NestedChild_ReturnsFullPath()
    {
        // Arrange
        var grandchild = new TestContainer(Context) { Name = "Grandchild" };
        var child = new TestContainer(Context) { Name = "Child", Child = grandchild };
        var root = new TestContainer(Context) { Name = "Root", Child = child };
        RootManager.Root = root;

        // Act
        var path = Resolver.GetPath(grandchild, PathStyle.Canonical);

        // Assert
        Assert.Equal("/Child/Child", path);
    }

    [Fact]
    public void GetPath_AfterDetach_ReturnsNull()
    {
        // Arrange
        var child = new TestContainer(Context) { Name = "Child" };
        var root = new TestContainer(Context) { Name = "Root", Child = child };
        RootManager.Root = root;

        // Verify initial path
        var initialPath = Resolver.GetPath(child, PathStyle.Canonical);
        Assert.Equal("/Child", initialPath);

        // Act - detach
        root.Child = null;
        var pathAfterDetach = Resolver.GetPath(child, PathStyle.Canonical);

        // Assert
        Assert.Null(pathAfterDetach);
    }

    [Fact]
    public void GetPath_AfterMove_ReturnsNewPath()
    {
        // Arrange
        var child1 = new TestContainer(Context) { Name = "Child1" };
        var child2 = new TestContainer(Context) { Name = "Child2" };
        var root = new TestContainer(Context) { Name = "Root", Child = child1 };
        RootManager.Root = root;

        // Verify initial path
        var initialPath = Resolver.GetPath(child1, PathStyle.Canonical);
        Assert.Equal("/Child", initialPath);

        // Act - move child1 under child2, and child2 to root.Child
        child2.Child = child1;
        root.Child = child2;
        var newPath = Resolver.GetPath(child1, PathStyle.Canonical);

        // Assert
        Assert.Equal("/Child/Child", newPath);
    }

    [Fact]
    public void GetPath_CyclicReference_DoesNotHang()
    {
        // Arrange
        var node1 = new TestContainer(Context) { Name = "Node1" };
        var node2 = new TestContainer(Context) { Name = "Node2" };
        var root = new TestContainer(Context) { Name = "Root", Child = node1 };
        RootManager.Root = root;
        node1.Child = node2;
        node2.Child = node1; // Create cycle

        // Act - should not hang
        var path = Resolver.GetPath(node2, PathStyle.Canonical);

        // Assert - should still return path from root
        Assert.Equal("/Child/Child", path);
    }

    [Fact]
    public void GetPath_SelfReference_DoesNotHang()
    {
        // Arrange
        var node = new TestContainer(Context) { Name = "Node" };
        var root = new TestContainer(Context) { Name = "Root", Child = node };
        RootManager.Root = root;
        node.Child = node; // Self reference

        // Act - should not hang
        var path = Resolver.GetPath(node, PathStyle.Canonical);

        // Assert
        Assert.Equal("/Child", path);
    }

    [Fact]
    public void GetPaths_DetachedSubject_ReturnsEmpty()
    {
        // Arrange
        var detached = new TestContainer(Context) { Name = "Detached" };
        var root = new TestContainer(Context) { Name = "Root" };
        RootManager.Root = root;

        // Act
        var paths = Resolver.GetPaths(detached, PathStyle.Canonical);

        // Assert
        Assert.Empty(paths);
    }

    [Fact]
    public void GetPath_InlinePaths_ReturnsPathWithoutPropertyName()
    {
        // Arrange
        var notes = new TestContainerWithChildren(Context) { Name = "Notes" };
        var root = new TestContainerWithChildren(Context) { Name = "Root" };
        root.Children = new Dictionary<string, TestContainerWithChildren> { ["Notes"] = notes };
        RootManager.Root = root;

        // Act
        var path = Resolver.GetPath(notes, PathStyle.Canonical);

        // Assert - Should be "/Notes" not "/Children[Notes]"
        Assert.Equal("/Notes", path);
    }

    [Fact]
    public void GetPath_InlinePaths_Nested_ReturnsFullPath()
    {
        // Arrange
        var page = new TestContainerWithChildren(Context) { Name = "Page" };
        var folder = new TestContainerWithChildren(Context) { Name = "Folder" };
        folder.Children = new Dictionary<string, TestContainerWithChildren> { ["Page"] = page };
        var root = new TestContainerWithChildren(Context) { Name = "Root" };
        root.Children = new Dictionary<string, TestContainerWithChildren> { ["Folder"] = folder };
        RootManager.Root = root;

        // Act
        var path = Resolver.GetPath(page, PathStyle.Canonical);

        // Assert - Should be "/Folder/Page" not "/Children[Folder]/Children[Page]"
        Assert.Equal("/Folder/Page", path);
    }

    [Fact]
    public void GetPath_InlinePaths_KeyWithDot_ReturnsPathWithDot()
    {
        // Arrange
        var setupMd = new TestContainerWithChildren(Context) { Name = "Setup.md" };
        var root = new TestContainerWithChildren(Context) { Name = "Root" };
        root.Children = new Dictionary<string, TestContainerWithChildren> { ["Setup.md"] = setupMd };
        RootManager.Root = root;

        // Act
        var path = Resolver.GetPath(setupMd, PathStyle.Canonical);

        // Assert - Dots are fine in keys with slash-based paths (no brackets needed)
        Assert.Equal("/Setup.md", path);
    }

    [Fact]
    public void GetPath_PropertyTakesPrecedenceOverInlinePathsKey()
    {
        // Arrange - "Child" exists as both property name and dictionary key
        var childProperty = new TestContainerWithChildren(Context) { Name = "Via Property" };
        var childInDict = new TestContainerWithChildren(Context) { Name = "Via Dictionary" };
        var root = new TestContainerWithChildren(Context) { Name = "Root" };
        root.Child = childProperty;
        root.Children = new Dictionary<string, TestContainerWithChildren> { ["Child"] = childInDict };
        RootManager.Root = root;

        // Act - Get path for the property-based child
        var pathForProperty = Resolver.GetPath(childProperty, PathStyle.Canonical);

        // Assert - Property path is /Child
        Assert.Equal("/Child", pathForProperty);

        // Resolving /Child should give the property, not the dictionary entry
        var resolved = Resolver.ResolveSubject("/Child", PathStyle.Canonical);
        Assert.Same(childProperty, resolved);
    }

    #endregion

    #region Route paths

    [Fact]
    public void GetPath_Route_SimplePath_SameAsCanonical()
    {
        // Arrange
        var child = new TestContainer(Context) { Name = "Child" };
        var root = new TestContainer(Context) { Name = "Root", Child = child };
        RootManager.Root = root;

        // Act
        var path = Resolver.GetPath(child, PathStyle.Route);

        // Assert - simple paths are identical across styles
        Assert.Equal("/Child", path);
    }

    [Fact]
    public void GetPath_Route_InlinePaths_SameAsCanonical()
    {
        // Arrange
        var notes = new TestContainerWithChildren(Context) { Name = "Notes" };
        var root = new TestContainerWithChildren(Context) { Name = "Root" };
        root.Children = new Dictionary<string, TestContainerWithChildren> { ["Notes"] = notes };
        RootManager.Root = root;

        // Act
        var path = Resolver.GetPath(notes, PathStyle.Route);

        // Assert - InlinePaths are the same for both styles
        Assert.Equal("/Notes", path);
    }

    [Fact]
    public void WhenSubjectHasMultipleParents_ThenShortestPathIsReturnedFirst()
    {
        // Arrange
        var shared = new TestContainer(Context) { Name = "Shared" };
        var intermediate = new TestContainer(Context) { Name = "Intermediate", Child = shared };
        var root = new TestContainer(Context) { Name = "Root", Child = intermediate };
        root.Children = new Dictionary<string, TestContainer> { ["Shortcut"] = shared };
        RootManager.Root = root;

        // Act
        var firstPath = Resolver.GetPath(shared, PathStyle.Canonical);
        var allPaths = Resolver.GetPaths(shared, PathStyle.Canonical);

        // Assert
        Assert.Equal(2, allPaths.Count);
        Assert.Equal("/Children[Shortcut]", allPaths[0]);
        Assert.Equal("/Child/Child", allPaths[1]);
        Assert.Equal("/Children[Shortcut]", firstPath);
    }

    #endregion

    #region Ancestors with several parents

    [Fact]
    public void WhenASubjectIsHeldShallowerThanThroughItsFirstParent_ThenItsDescendantFollowsTheFirstParent()
    {
        // Arrange
        var (shared, leaf, _) = CreateSharedSubjectHeldDeeperFirst();

        // Act
        var sharedPaths = Resolver.GetPaths(shared, PathStyle.Canonical);
        var leafPath = Resolver.GetPath(leaf, PathStyle.Canonical);

        // Assert
        Assert.Equal(["/Children[Short]", "/Child/Child"], sharedPaths);
        Assert.Equal("/Child/Child/Child", leafPath);
    }

    [Fact]
    public void WhenTheFirstParentOfAnAncestorHoldsItAgain_ThenItsDescendantFollowsTheParentThatIsFirstNow()
    {
        // Arrange
        var (shared, leaf, intermediate) = CreateSharedSubjectHeldDeeperFirst();

        // Act
        intermediate.Child = null;
        intermediate.Child = shared;

        // Assert
        Assert.Equal(["/Children[Short]", "/Child/Child"], Resolver.GetPaths(shared, PathStyle.Canonical));
        Assert.Equal("/Children[Short]/Child", Resolver.GetPath(leaf, PathStyle.Canonical));
    }

    [Fact]
    public void WhenTheFirstParentOfAnAncestorReleasesIt_ThenItsDescendantFollowsTheNextParent()
    {
        // Arrange
        var (_, leaf, intermediate) = CreateSharedSubjectHeldDeeperFirst();
        Assert.Equal("/Child/Child/Child", Resolver.GetPath(leaf, PathStyle.Canonical));
        var before = Resolver.PathsVersion;

        // Act
        intermediate.Child = null;

        // Assert
        Assert.NotEqual(before, Resolver.PathsVersion);
        Assert.Equal("/Children[Short]/Child", Resolver.GetPath(leaf, PathStyle.Canonical));
    }

    [Fact]
    public void WhenAListHoldsASubjectTwice_ThenItsPathIsAtItsFirstPosition()
    {
        // Arrange
        var first = new TestContainer(Context) { Name = "First" };
        var second = new TestContainer(Context) { Name = "Second" };
        var root = new TestContainerWithItemList(Context);
        RootManager.Root = root;
        root.Items = [first, second, first];
        var pathsBefore = Resolver.GetPaths(first, PathStyle.Canonical);

        // Act
        root.Items = [second, first, first];
        var pathsAfterReorder = Resolver.GetPaths(first, PathStyle.Canonical);
        var versionAfterReorder = Resolver.PathsVersion;
        root.Items = [second, first];

        // Assert
        Assert.Equal(["/Items[0]"], pathsBefore);
        Assert.Equal(["/Items[1]"], pathsAfterReorder);
        Assert.Equal(["/Items[1]"], Resolver.GetPaths(first, PathStyle.Canonical));
        Assert.Equal(versionAfterReorder, Resolver.PathsVersion);
    }

    [Fact]
    public void WhenTheFirstParentOfAnAncestorLeadsIntoACycle_ThenThePathFollowsItsNextParent()
    {
        // Arrange
        var (cycleEntry, sharedInCycle, leaf, _) = CreateCycleMovedUnderAnotherParent();

        // Act
        var cycleEntryPaths = Resolver.GetPaths(cycleEntry, PathStyle.Canonical);
        var sharedPaths = Resolver.GetPaths(sharedInCycle, PathStyle.Canonical);
        var leafPath = Resolver.GetPath(leaf, PathStyle.Canonical);

        // Assert
        Assert.Equal(["/Children[B]/Child"], cycleEntryPaths);
        Assert.Equal(["/Children[B]"], sharedPaths);
        Assert.Equal("/Children[B]/Child/Children[Leaf]", leafPath);
        Assert.Same(cycleEntry, Resolver.ResolveSubject(cycleEntryPaths[0], PathStyle.Canonical));
        Assert.Same(leaf, Resolver.ResolveSubject(leafPath!, PathStyle.Canonical));
    }

    [Fact]
    public void WhenTheFirstParentOfASubjectIsOutsideTheRoot_ThenItAndItsDescendantHaveOnlyPathsFromTheRoot()
    {
        // Arrange
        var shared = new TestContainer(Context) { Name = "Shared" };
        var leaf = new TestContainer(Context) { Name = "Leaf" };
        var root = new TestContainer(Context) { Name = "Root" };
        RootManager.Root = root;
        var outside = new TestContainer(Context) { Name = "Outside" };
        outside.Children = new Dictionary<string, TestContainer> { ["X"] = shared };
        root.Child = shared;
        shared.Child = leaf;

        // Act
        var sharedPaths = Resolver.GetPaths(shared, PathStyle.Canonical);
        var leafPath = Resolver.GetPath(leaf, PathStyle.Canonical);

        // Assert
        Assert.Equal(["/Child"], sharedPaths);
        Assert.Equal("/Child/Child", leafPath);
        Assert.Same(leaf, Resolver.ResolveSubject(leafPath!, PathStyle.Canonical));
    }

    [Fact]
    public void WhenAnAncestorIsHeldOnlyOutsideTheRoot_ThenTheSubjectHasNoPath()
    {
        // Arrange
        var leaf = new TestContainer(Context) { Name = "Leaf" };
        var middle = new TestContainer(Context) { Name = "Middle", Child = leaf };
        _ = new TestContainer(Context) { Name = "Outside", Child = middle };
        var root = new TestContainer(Context) { Name = "Root" };
        RootManager.Root = root;

        // Act
        var paths = Resolver.GetPaths(leaf, PathStyle.Canonical);

        // Assert
        Assert.Empty(paths);
    }

    [Fact]
    public void WhenNoRootIsSet_ThenAPathStartsAtTheAncestorWithoutParents()
    {
        // Arrange
        var leaf = new TestContainer(Context) { Name = "Leaf" };
        var middle = new TestContainer(Context) { Name = "Middle", Child = leaf };
        _ = new TestContainer(Context) { Name = "Top", Children = new Dictionary<string, TestContainer> { ["Middle"] = middle } };
        var resolver = new SubjectPathResolver(Context, () => null);

        // Act
        var path = resolver.GetPath(leaf, PathStyle.Canonical);

        // Assert
        Assert.Equal("/Children[Middle]/Child", path);
    }

    [Fact]
    public async Task WhenTheFirstParentOfAnAncestorLeadsIntoManySharedSubjectsOutsideTheRoot_ThenThePathIsFoundWithoutTryingEachChain()
    {
        // Arrange: every level holds the level below twice, so that 2^40 chains lead from the subject to a top outside the root.
        var root = new TestContainer(Context) { Name = "Root" };
        RootManager.Root = root;
        var subject = new TestContainer(Context) { Name = "Subject" };
        var level = new TestContainer(Context) { Name = "Level0", Child = subject };
        for (var depth = 1; depth <= 40; depth++)
        {
            var left = new TestContainer(Context) { Name = "Left", Child = level };
            var right = new TestContainer(Context) { Name = "Right", Child = level };
            level = new TestContainer(Context)
            {
                Name = $"Level{depth}",
                Children = new Dictionary<string, TestContainer> { ["Left"] = left, ["Right"] = right }
            };
        }

        root.Children = new Dictionary<string, TestContainer> { ["Subject"] = subject };

        // Act
        var paths = await Task.Run(() => Resolver.GetPaths(subject, PathStyle.Canonical)).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(["/Children[Subject]"], paths);
    }

    // The deeper parent of the shared subject is its first one: root.Child = intermediate and intermediate.Child = shared
    // are set before root.Children[Short] = shared.
    private (TestContainer Shared, TestContainer Leaf, TestContainer Intermediate) CreateSharedSubjectHeldDeeperFirst()
    {
        var shared = new TestContainer(Context) { Name = "Shared" };
        var leaf = new TestContainer(Context) { Name = "Leaf" };
        var intermediate = new TestContainer(Context) { Name = "Intermediate" };
        var root = new TestContainer(Context) { Name = "Root" };
        RootManager.Root = root;
        root.Child = intermediate;
        intermediate.Child = shared;
        root.Children = new Dictionary<string, TestContainer> { ["Short"] = shared };
        shared.Child = leaf;
        return (shared, leaf, intermediate);
    }

    // A cycle moved under another parent: the root held the cycle entry, which holds the shared subject, which holds the
    // cycle entry; then the root holds the shared subject and releases the cycle entry, so that each is the first parent
    // of the other.
    internal static (TestContainer CycleEntry, TestContainer SharedInCycle, TestContainer Leaf, TestContainer Root) CreateCycleMovedUnderAnotherParent(
        IInterceptorSubjectContext context, RootManager rootManager)
    {
        var cycleEntry = new TestContainer(context) { Name = "CycleEntry" };
        var sharedInCycle = new TestContainer(context) { Name = "SharedInCycle" };
        var leaf = new TestContainer(context) { Name = "Leaf" };
        var root = new TestContainer(context) { Name = "Root" };
        rootManager.Root = root;
        root.Child = cycleEntry;
        cycleEntry.Child = sharedInCycle;
        cycleEntry.Children = new Dictionary<string, TestContainer> { ["Leaf"] = leaf };
        sharedInCycle.Child = cycleEntry;
        root.Children = new Dictionary<string, TestContainer> { ["B"] = sharedInCycle };
        root.Child = null;
        return (cycleEntry, sharedInCycle, leaf, root);
    }

    private (TestContainer CycleEntry, TestContainer SharedInCycle, TestContainer Leaf, TestContainer Root) CreateCycleMovedUnderAnotherParent()
        => CreateCycleMovedUnderAnotherParent(Context, RootManager);

    #endregion

    #region CanonicalToRoute conversion

    [Theory]
    [InlineData("/Child", "/Child")]
    [InlineData("/Items[0]/Name", "/Items/0/Name")]
    [InlineData("/Children[Notes]/Child", "/Children/Notes/Child")]
    [InlineData("/", "/")]
    public void CanonicalToRoute_ConvertsCorrectly(string canonical, string expected)
    {
        var route = SubjectPathResolver.CanonicalToRoute(canonical);
        Assert.Equal(expected, route);
    }

    #endregion
}
