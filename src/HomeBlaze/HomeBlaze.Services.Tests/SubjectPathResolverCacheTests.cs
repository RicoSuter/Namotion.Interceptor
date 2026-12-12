using HomeBlaze.Abstractions;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Services.Tests.Models;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.Services.Tests;

/// <summary>
/// Tests for SubjectPathResolver cache invalidation behavior.
/// </summary>
public class SubjectPathResolverCacheTests : SubjectPathResolverTestBase
{
    [Fact]
    public void GetPath_CacheInvalidatedOnDetach_ReturnsNull()
    {
        // Arrange
        var child = new TestContainer(Context) { Name = "Child" };
        var root = new TestContainer(Context) { Name = "Root", Child = child };
        RootManager.Root = root;

        // Get initial path (caches it)
        var path1 = Resolver.GetPath(child, PathStyle.Canonical);
        Assert.Equal("/Child", path1);

        // Act - detach and get again
        root.Child = null;
        var path2 = Resolver.GetPath(child, PathStyle.Canonical);

        // Assert
        Assert.Null(path2);
    }

    [Fact]
    public void WhenResolverIsNotRegisteredAsALifecycleHandler_ThenItsCacheFollowsADetach()
    {
        // Arrange
        var context = InterceptorSubjectContext
            .Create()
            .WithFullPropertyTracking()
            .WithRegistry();
        var child = new TestContainer(context) { Name = "Child" };
        var root = new TestContainer(context) { Name = "Root", Child = child };
        var resolver = new SubjectPathResolver(context, () => root);
        Assert.Equal("/Child", resolver.GetPath(child, PathStyle.Canonical));

        // Act
        root.Child = null;
        var path = resolver.GetPath(child, PathStyle.Canonical);

        // Assert
        Assert.Null(path);
    }

    [Fact]
    public void GetPath_CacheInvalidatedOnAttach_ReturnsUpdatedPath()
    {
        // Arrange
        var child = new TestContainer(Context) { Name = "Child" };
        var root = new TestContainer(Context) { Name = "Root" };
        RootManager.Root = root;

        // Get initial path for detached subject (caches null)
        var path1 = Resolver.GetPath(child, PathStyle.Canonical);
        Assert.Null(path1);

        // Act - attach and get again
        root.Child = child;
        var path2 = Resolver.GetPath(child, PathStyle.Canonical);

        // Assert
        Assert.Equal("/Child", path2);
    }

    [Fact]
    public void ResolveSubject_CacheInvalidatedOnAttach_ResolvesNewChild()
    {
        // Arrange
        var child = new TestContainer(Context) { Name = "Child" };
        var root = new TestContainer(Context) { Name = "Root" };
        RootManager.Root = root;

        // Resolve before attachment (caches null)
        var result1 = Resolver.ResolveSubject("/Child", PathStyle.Canonical, relativeTo: null, FixedPermissions.Unrestricted);
        Assert.Null(result1);

        // Act - attach and resolve again
        root.Child = child;
        var result2 = Resolver.ResolveSubject("/Child", PathStyle.Canonical, relativeTo: null, FixedPermissions.Unrestricted);

        // Assert
        Assert.Same(child, result2);
    }

    [Fact]
    public void WhenSubjectIsDetachedWhileItsPathIsResolved_ThenLaterResolveReturnsNull()
    {
        // Arrange
        var key = new CallbackKey("a");
        var child = new TestContainer(Context) { Name = "Child" };
        var root = new TestContainerWithCallbackKeys(Context)
        {
            Items = new Dictionary<CallbackKey, TestContainer> { [key] = child }
        };
        RootManager.Root = root;
        key.OnFormat = () => root.Items = new Dictionary<CallbackKey, TestContainer>();

        // Act
        var resolvedDuringDetach = Resolver.ResolveSubject("/Items[a]", PathStyle.Canonical, relativeTo: null, FixedPermissions.Unrestricted);
        var resolvedAfterDetach = Resolver.ResolveSubject("/Items[a]", PathStyle.Canonical, relativeTo: null, FixedPermissions.Unrestricted);

        // Assert
        Assert.Same(child, resolvedDuringDetach);
        Assert.Null(resolvedAfterDetach);
    }

    [Fact]
    public void WhenSubjectIsDetachedWhileItsPathIsBuilt_ThenLaterGetPathReturnsNull()
    {
        // Arrange
        var key = new CallbackKey("a");
        var child = new TestContainer(Context) { Name = "Child" };
        var root = new TestContainerWithCallbackKeys(Context)
        {
            Items = new Dictionary<CallbackKey, TestContainer> { [key] = child }
        };
        RootManager.Root = root;
        key.OnFormat = () => root.Items = new Dictionary<CallbackKey, TestContainer>();

        // Act
        var pathDuringDetach = Resolver.GetPath(child, PathStyle.Canonical);
        var pathAfterDetach = Resolver.GetPath(child, PathStyle.Canonical);

        // Assert
        Assert.Equal("/Items[a]", pathDuringDetach);
        Assert.Null(pathAfterDetach);
    }

    [Fact]
    public void WhenListIsReordered_ThenPathsAndResolutionFollowTheNewOrder()
    {
        // Arrange
        var first = new TestContainer(Context) { Name = "First" };
        var second = new TestContainer(Context) { Name = "Second" };
        var root = new TestContainerWithItemList(Context) { Items = [first, second] };
        RootManager.Root = root;
        var pathBefore = Resolver.GetPath(first, PathStyle.Canonical);
        var resolvedBefore = Resolver.ResolveSubject("/Items[0]", PathStyle.Canonical, relativeTo: null, FixedPermissions.Unrestricted);
        var versionBefore = Resolver.PathsVersion;

        // Act
        root.Items = [second, first];

        // Assert
        Assert.Equal("/Items[0]", pathBefore);
        Assert.Same(first, resolvedBefore);
        Assert.NotEqual(versionBefore, Resolver.PathsVersion);
        Assert.Equal("/Items[1]", Resolver.GetPath(first, PathStyle.Canonical));
        Assert.Same(second, Resolver.ResolveSubject("/Items[0]", PathStyle.Canonical, relativeTo: null, FixedPermissions.Unrestricted));
    }

    [Fact]
    public void WhenDictionaryEntryIsReKeyed_ThenPathsAndResolutionFollowTheNewKey()
    {
        // Arrange
        var child = new TestContainer(Context) { Name = "Child" };
        var root = new TestContainer(Context)
        {
            Name = "Root",
            Children = new Dictionary<string, TestContainer> { ["Motor"] = child }
        };
        RootManager.Root = root;
        var pathBefore = Resolver.GetPath(child, PathStyle.Canonical);
        var resolvedBefore = Resolver.ResolveSubject("/Children[Motor]", PathStyle.Canonical, relativeTo: null, FixedPermissions.Unrestricted);

        // Act
        root.Children = new Dictionary<string, TestContainer> { ["Engine"] = child };

        // Assert
        Assert.Equal("/Children[Motor]", pathBefore);
        Assert.Same(child, resolvedBefore);
        Assert.Equal("/Children[Engine]", Resolver.GetPath(child, PathStyle.Canonical));
        Assert.Null(Resolver.ResolveSubject("/Children[Motor]", PathStyle.Canonical, relativeTo: null, FixedPermissions.Unrestricted));
        Assert.Same(child, Resolver.ResolveSubject("/Children[Engine]", PathStyle.Canonical, relativeTo: null, FixedPermissions.Unrestricted));
    }

    [Fact]
    public void WhenTwoDictionaryKeysAreSwapped_ThenPathsAndResolutionFollowTheNewKeys()
    {
        // Arrange
        var left = new TestContainer(Context) { Name = "Left" };
        var right = new TestContainer(Context) { Name = "Right" };
        var root = new TestContainer(Context)
        {
            Name = "Root",
            Children = new Dictionary<string, TestContainer> { ["Left"] = left, ["Right"] = right }
        };
        RootManager.Root = root;
        var leftPathBefore = Resolver.GetPath(left, PathStyle.Canonical);
        var resolvedBefore = Resolver.ResolveSubject("/Children[Left]", PathStyle.Canonical, relativeTo: null, FixedPermissions.Unrestricted);

        // Act
        root.Children = new Dictionary<string, TestContainer> { ["Left"] = right, ["Right"] = left };

        // Assert
        Assert.Equal("/Children[Left]", leftPathBefore);
        Assert.Same(left, resolvedBefore);
        Assert.Equal("/Children[Right]", Resolver.GetPath(left, PathStyle.Canonical));
        Assert.Equal("/Children[Left]", Resolver.GetPath(right, PathStyle.Canonical));
        Assert.Same(right, Resolver.ResolveSubject("/Children[Left]", PathStyle.Canonical, relativeTo: null, FixedPermissions.Unrestricted));
        Assert.Same(left, Resolver.ResolveSubject("/Children[Right]", PathStyle.Canonical, relativeTo: null, FixedPermissions.Unrestricted));
    }

    [Fact]
    public void WhenDictionaryIsAssignedAgainWithTheSameEntries_ThenPathsVersionIsUnchanged()
    {
        // Arrange
        var child = new TestContainer(Context) { Name = "Child" };
        var root = new TestContainer(Context)
        {
            Name = "Root",
            Children = new Dictionary<string, TestContainer> { ["Motor"] = child }
        };
        RootManager.Root = root;
        var versionBefore = Resolver.PathsVersion;

        // Act
        root.Children = new Dictionary<string, TestContainer> { ["Motor"] = child };

        // Assert
        Assert.Equal(versionBefore, Resolver.PathsVersion);
    }

    [Fact]
    public void WhenDictionaryIsRebuiltInAnotherOrderWithTheSameKeys_ThenPathsVersionIsUnchanged()
    {
        // Arrange
        var first = new TestContainer(Context) { Name = "First" };
        var second = new TestContainer(Context) { Name = "Second" };
        var root = new TestContainer(Context)
        {
            Name = "Root",
            Children = new Dictionary<string, TestContainer> { ["First"] = first, ["Second"] = second }
        };
        RootManager.Root = root;
        var versionBefore = Resolver.PathsVersion;

        // Act
        root.Children = new Dictionary<string, TestContainer> { ["Second"] = second, ["First"] = first };

        // Assert
        Assert.Equal(versionBefore, Resolver.PathsVersion);
    }

    [Fact]
    public void WhenPathIsBuiltBeforeTheListIndicesAreRefreshed_ThenLaterGetPathReturnsTheNewIndex()
    {
        // Arrange
        var retained = new TestContainer(Context) { Name = "Retained" };
        var inserted = new TestContainer(Context) { Name = "Inserted" };
        var root = new TestContainerWithItemList(Context) { Items = [retained] };
        RootManager.Root = root;

        // Runs after the resolver handled the attach and before the registry refreshes the index of the retained entry.
        string? pathBeforeRefresh = null;
        Context.AddService(new AttachHook(inserted, () => pathBeforeRefresh = Resolver.GetPath(retained, PathStyle.Canonical)));

        // Act
        root.Items = [inserted, retained];
        var pathAfterRefresh = Resolver.GetPath(retained, PathStyle.Canonical);

        // Assert
        Assert.Equal("/Items[0]", pathBeforeRefresh);
        Assert.Equal("/Items[1]", pathAfterRefresh);
    }

    [Fact]
    public void WhenPropertyIsAddedAtRunTimeWithTheNameOfAnInlinePath_ThenResolveFollowsTheProperty()
    {
        // Arrange
        var child = new TestContainerWithChildren(Context) { Name = "Child" };
        var root = new TestContainerWithChildren(Context)
        {
            Children = new Dictionary<string, TestContainerWithChildren> { ["Shadowed"] = child }
        };
        RootManager.Root = root;
        var resolvedBefore = Resolver.ResolveSubject("/Shadowed", PathStyle.Canonical, relativeTo: null, FixedPermissions.Unrestricted);

        // Act
        root.TryGetRegisteredSubject()!.AddProperty("Shadowed", typeof(TestContainerWithChildren), _ => null, null);
        var resolvedAfter = Resolver.ResolveSubject("/Shadowed", PathStyle.Canonical, relativeTo: null, FixedPermissions.Unrestricted);

        // Assert
        Assert.Same(child, resolvedBefore);
        Assert.Null(resolvedAfter);
    }

    [Fact]
    public void WhenPathsAreReadWhileASubjectIsAttachedAgainBeforeItInheritsTheContext_ThenTheyAreCurrentOnceItIsAttached()
    {
        // Arrange: the detach removes the context that holds the registry from the fallback contexts of the child.
        var child = new TestContainer(Context) { Name = "Child" };
        var root = new TestContainer(Context) { Name = "Root", Child = child };
        RootManager.Root = root;
        root.Child = null;
        Context.AddService(new BeforeContextInheritanceAttachHook(child, () => Resolver.GetPaths(child, PathStyle.Canonical)));

        // Act
        root.Child = child;
        var paths = Resolver.GetPaths(child, PathStyle.Canonical);

        // Assert
        Assert.Equal(["/Child"], paths);
    }

    [Fact]
    public void WhenResolverIsAddedBeforeTheRegistry_ThenItsLifecycleHandlersRunAfterTheRegistry()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create();
        context.AddService(new SubjectPathResolver(context, () => null));

        // Act
        context.WithRegistry();

        // Assert
        var lifecycleHandlers = context.GetServices<ILifecycleHandler>().ToList();
        Assert.True(
            lifecycleHandlers.FindIndex(handler => handler is SubjectRegistry) <
            lifecycleHandlers.FindIndex(handler => handler is SubjectPathResolver));

        var propertyLifecycleHandlers = context.GetServices<IPropertyLifecycleHandler>().ToList();
        Assert.True(
            propertyLifecycleHandlers.FindIndex(handler => handler is SubjectRegistry) <
            propertyLifecycleHandlers.FindIndex(handler => handler is SubjectPathResolver));
    }

    /// <summary>
    /// Runs an action once, when the subject is attached, after the lifecycle handlers that were added before it.
    /// </summary>
    private sealed class AttachHook(IInterceptorSubject subject, Action action) : ILifecycleHandler
    {
        private Action? _action = action;

        public void HandleLifecycleChange(SubjectLifecycleChange change)
        {
            if (_action is { } pending && change.IsPropertyReferenceAdded && change.Subject == subject)
            {
                _action = null;
                pending();
            }
        }
    }

    /// <summary>
    /// Runs an action once, when the subject is attached, after the registry and the resolver and before the subject inherits the context.
    /// </summary>
    // After the resolver, so that its invalidation on attach does not clear what the action caches.
    [RunsAfter(typeof(SubjectRegistry))]
    [RunsAfter(typeof(SubjectPathResolver))]
    [RunsBefore(typeof(ContextInheritanceHandler))]
    private sealed class BeforeContextInheritanceAttachHook(IInterceptorSubject subject, Action action) : ILifecycleHandler
    {
        private Action? _action = action;

        public void HandleLifecycleChange(SubjectLifecycleChange change)
        {
            if (_action is { } pending && change.IsPropertyReferenceAdded && change.Subject == subject)
            {
                _action = null;
                pending();
            }
        }
    }

    [Fact]
    public void WhenEqualSubjectsSitAtTwoPositions_ThenEachGetsItsOwnPath()
    {
        // Arrange
        var first = new TestEqualItem();
        var second = new TestEqualItem();
        var root = new TestEqualItemList(Context) { Items = [first, second] };
        RootManager.Root = root;

        // Act
        var firstPath = Resolver.GetPath(first, PathStyle.Canonical);
        var secondPath = Resolver.GetPath(second, PathStyle.Canonical);

        // Assert
        Assert.Equal("/Items[0]", firstPath);
        Assert.Equal("/Items[1]", secondPath);
    }
}
