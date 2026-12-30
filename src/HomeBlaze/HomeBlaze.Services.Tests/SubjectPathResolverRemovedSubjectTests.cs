using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using HomeBlaze.Abstractions;
using HomeBlaze.Services.Tests.Models;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;

namespace HomeBlaze.Services.Tests;

/// <summary>
/// Tests that <see cref="SubjectPathResolver"/> keeps no subject that left the graph, also when no structure change
/// follows the removal.
/// </summary>
public class SubjectPathResolverRemovedSubjectTests : SubjectPathResolverTestBase
{
    [Fact]
    public async Task WhenThePathOfARemovedSubjectIsRead_ThenTheSubjectIsCollected()
    {
        // Arrange
        var root = new TestContainer(Context) { Name = "Root" };
        RootManager.Root = root;

        // Act
        var reference = RemoveChildAndReadItsPath(root);

        // Assert
        await AssertCollectedAsync([reference]);
        GC.KeepAlive(root);
    }

    [Fact]
    public async Task WhenASubjectIsRemovedRightAfterTheVersionIsComparedForItsPath_ThenTheSubjectIsCollected()
    {
        // Arrange
        var registry = new CallbackRegistry(Context.GetService<ISubjectRegistry>());
        var registryContext = InterceptorSubjectContext.Create();
        registryContext.AddService<ISubjectRegistry>(registry);
        var root = new TestContainerWithCallbackKeys(Context);
        var resolver = AddResolver(registryContext, root);

        // Act
        var reference = RemoveItemAfterVersionRead(root, registry, resolver);

        // Assert
        await AssertCollectedAsync([reference]);
        GC.KeepAlive(root);
        GC.KeepAlive(resolver);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenASubjectIsRemovedWhileAPathResolvesToIt_ThenTheSubjectIsCollected(bool isRecorded)
    {
        // Arrange
        var root = new TestContainerWithCallbackKeys(Context);
        RootManager.Root = root;
        var recorder = isRecorded ? new DiscardingRecorder() : null;

        // Act
        var reference = RemoveItemDuring(root, item => Assert.Same(item, Resolver.ResolveSubject("/Items[a]", PathStyle.Canonical, null, recorder)));

        // Assert
        await AssertCollectedAsync([reference]);
        GC.KeepAlive(root);
    }

    // The subject itself stays, so only the route of its paths leads to the removed parent.
    [Fact]
    public async Task WhenAParentIsRemovedWhileTheRouteOfAPathIsRecorded_ThenTheParentIsCollected()
    {
        // Arrange
        var key = new CallbackKey("a");
        var shared = new TestContainer { Name = "Shared" };
        var root = new TestContainerWithCallbackKeys(Context)
        {
            Items = new Dictionary<CallbackKey, TestContainer> { [key] = shared }
        };
        RootManager.Root = root;

        // Act
        var reference = RemoveSecondParentDuringGetPath(root, key, shared);

        // Assert
        await AssertCollectedAsync([reference]);
        Assert.Equal("/Items[a]", Resolver.GetPath(shared, PathStyle.Canonical));
        GC.KeepAlive(root);
    }

    // Nothing intercepts the property, so neither of its changes is a structure change that clears the cache.
    [Fact]
    public async Task WhenAPathResolvesToASubjectOutsideTheGraph_ThenItIsNotKept()
    {
        // Arrange
        var root = new TestContainerWithPlainProperties(Context);
        RootManager.Root = root;

        // Act
        var reference = ResolvePlainSubject(root);

        // Assert
        Assert.Null(Resolver.ResolveSubject("/Plain", PathStyle.Canonical));
        await AssertCollectedAsync([reference]);
        GC.KeepAlive(root);
    }

    // Not inlined, like the others below, so that no local of the caller keeps the removed subject alive.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private WeakReference RemoveChildAndReadItsPath(TestContainer root)
    {
        var child = new TestContainer { Name = "Child" };
        root.Child = child;
        Assert.Equal("/Child", Resolver.GetPath(child, PathStyle.Canonical));

        root.Child = null;
        Assert.Null(Resolver.GetPath(child, PathStyle.Canonical));
        return new WeakReference(child);
    }

    // The key is formatted after the lookup read the version it starts with, so the next read is the comparison.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference RemoveItemAfterVersionRead(
        TestContainerWithCallbackKeys root, CallbackRegistry registry, SubjectPathResolver resolver)
    {
        var key = new CallbackKey("a");
        var item = new TestContainer { Name = "Item" };
        root.Items = new Dictionary<CallbackKey, TestContainer> { [key] = item };
        key.OnFormat = () => registry.OnVersionRead = () => root.Items = new Dictionary<CallbackKey, TestContainer>();

        Assert.Equal("/Items[a]", resolver.GetPath(item, PathStyle.Canonical));
        Assert.Empty(root.Items);
        return new WeakReference(item);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private WeakReference ResolvePlainSubject(TestContainerWithPlainProperties root)
    {
        var subject = new TestContainer { Name = "Plain" };
        root.Plain = subject;
        Assert.Same(subject, Resolver.ResolveSubject("/Plain", PathStyle.Canonical));

        root.Plain = null;
        return new WeakReference(subject);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference RemoveItemDuring(TestContainerWithCallbackKeys root, Action<TestContainer> lookUp)
    {
        var key = new CallbackKey("a");
        var item = new TestContainer { Name = "Item" };
        root.Items = new Dictionary<CallbackKey, TestContainer> { [key] = item };
        key.OnFormat = () => root.Items = new Dictionary<CallbackKey, TestContainer>();

        lookUp(item);
        Assert.Empty(root.Items);
        return new WeakReference(item);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private WeakReference RemoveSecondParentDuringGetPath(TestContainerWithCallbackKeys root, CallbackKey key, TestContainer shared)
    {
        var parent = new TestContainer { Name = "Parent", Child = shared };
        root.Items = new Dictionary<CallbackKey, TestContainer> { [key] = shared, [new CallbackKey("b")] = parent };
        key.OnFormat = () => root.Items = new Dictionary<CallbackKey, TestContainer> { [key] = shared };

        Assert.Equal("/Items[a]", Resolver.GetPath(shared, PathStyle.Canonical, new DiscardingRecorder()));
        Assert.Single(root.Items);
        return new WeakReference(parent);
    }

    // A method of its own, because the resolver keeps everything that is captured where the lambda is.
    private SubjectPathResolver AddResolver(IInterceptorSubjectContext registryContext, IInterceptorSubject root)
    {
        var resolver = new SubjectPathResolver(registryContext, () => root);
        Context.AddService<ISubjectPathResolver>(resolver);
        return resolver;
    }

    private static Task AssertCollectedAsync(IEnumerable<WeakReference> references)
    {
        var remaining = references.ToList();
        return AsyncTestHelpers.WaitUntilAsync(() =>
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            remaining.RemoveAll(reference => !reference.IsAlive);
            return remaining.Count == 0;
        }, message: "A removed subject was not collected.");
    }

    // Runs the callback once, after the next read of the version took its value.
    private sealed class CallbackRegistry(ISubjectRegistry registry) : ISubjectRegistry
    {
        public Action? OnVersionRead { get; set; }

        public IReadOnlyDictionary<IInterceptorSubject, RegisteredSubject> KnownSubjects => registry.KnownSubjects;

        public long StructureVersion
        {
            get
            {
                var version = registry.StructureVersion;
                var onVersionRead = OnVersionRead;
                OnVersionRead = null;
                onVersionRead?.Invoke();
                return version;
            }
        }

        public RegisteredSubject? TryGetRegisteredSubject(IInterceptorSubject subject) => registry.TryGetRegisteredSubject(subject);
    }

    private sealed class DiscardingRecorder : ISubjectPathRecorder
    {
        public void AddProperty(PropertyReference property)
        {
        }

        public void AddParentStep(IInterceptorSubject subject, ImmutableArray<SubjectPropertyParent> parents)
        {
        }

        public void MarkUnbounded()
        {
        }
    }
}
