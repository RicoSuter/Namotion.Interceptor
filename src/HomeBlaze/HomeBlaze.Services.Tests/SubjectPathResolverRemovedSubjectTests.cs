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
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenThePathOfARemovedSubjectIsRead_ThenTheSubjectIsCollected(bool isRecorded)
    {
        // Arrange
        var root = new TestContainer(Context) { Name = "Root" };
        RootManager.Root = root;

        // Act
        var reference = RemoveChildAndReadItsPath(root, isRecorded ? new DiscardingRecorder() : null);

        // Assert
        await AssertCollectedAsync([reference]);
        GC.KeepAlive(root);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenASubjectIsRemovedWhileItsPathIsBuilt_ThenTheSubjectIsCollected(bool isRecorded)
    {
        // Arrange
        var root = new TestContainerWithCallbackKeys(Context);
        RootManager.Root = root;
        var recorder = isRecorded ? new DiscardingRecorder() : null;

        // Act
        var reference = RemoveItemDuring(root, item => Assert.Equal("/Items[a]", Resolver.GetPath(item, PathStyle.Canonical, recorder)));

        // Assert
        await AssertCollectedAsync([reference]);
        GC.KeepAlive(root);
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

    // Every round ends with the removal, so that no later structure change hides what the lookups left behind.
    [Fact]
    public async Task WhenPathsAreReadWhileSubjectsAreRemoved_ThenTheRemovedSubjectsAreCollectedAndThePathsAreCurrent()
    {
        // Arrange
        var rounds = new List<RemovalRound>();

        // Act
        for (var index = 0; index < 300; index++)
            rounds.Add(await RunRemovalRoundAsync(index));

        // Assert
        await AssertCollectedAsync(rounds.Select(round => round.Removed));
        Assert.All(rounds, round =>
        {
            Assert.Equal("/Items[0]", round.Resolver.GetPath(round.Kept, PathStyle.Canonical));
            Assert.Same(round.Kept, round.Resolver.ResolveSubject("/Items[0]", PathStyle.Canonical));
            Assert.Null(round.Resolver.ResolveSubject("/Items[1]", PathStyle.Canonical));
        });
    }

    // Not inlined, like the others below, so that no local of the caller keeps the removed subject alive.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private WeakReference RemoveChildAndReadItsPath(TestContainer root, ISubjectPathRecorder? recorder)
    {
        var child = new TestContainer { Name = "Child" };
        root.Child = child;
        Assert.Equal("/Child", Resolver.GetPath(child, PathStyle.Canonical, recorder));

        root.Child = null;
        Assert.Null(Resolver.GetPath(child, PathStyle.Canonical, recorder));
        return new WeakReference(child);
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

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<RemovalRound> RunRemovalRoundAsync(int index)
    {
        var context = InterceptorSubjectContext
            .Create()
            .WithFullPropertyTracking()
            .WithRegistry();

        var removed = new TestContainer { Name = "Removed" };
        var kept = new TestContainer { Name = "Kept" };
        var root = new TestContainerWithItemList(context);
        var resolver = AddResolver(context, root);
        root.Items = [removed, kept];

        var start = new Barrier(3);
        Task ReadAsync(ISubjectPathRecorder? recorder) => DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() =>
        {
            start.SignalAndWait();
            for (var read = 0; read < 20; read++)
            {
                resolver.GetPath(removed, PathStyle.Canonical, recorder);
                resolver.ResolveSubject("/Items[0]", PathStyle.Canonical, null, recorder);
                resolver.GetPath(kept, PathStyle.Canonical, recorder);
                resolver.ResolveSubject("/Items[1]", PathStyle.Canonical, null, recorder);
            }
        });

        var remove = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() =>
        {
            start.SignalAndWait();

            // Another moment of the reads in every round.
            Thread.SpinWait(index % 50 * 20);
            root.Items = [kept];
        });

        await Task.WhenAll(ReadAsync(recorder: null), ReadAsync(new DiscardingRecorder()), remove);
        return new RemovalRound(resolver, kept, new WeakReference(removed));
    }

    // A method of its own, because the resolver keeps everything that is captured where the lambda is.
    private static SubjectPathResolver AddResolver(IInterceptorSubjectContext context, IInterceptorSubject root)
    {
        var resolver = new SubjectPathResolver(context, () => root);
        context.AddService<ISubjectPathResolver>(resolver);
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

    private sealed record RemovalRound(SubjectPathResolver Resolver, TestContainer Kept, WeakReference Removed);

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
