using System.Reactive.Concurrency;
using System.Reactive.Linq;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Interceptors;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Tests.Models;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Lifecycle;
using Namotion.Interceptor.Tracking.Parent;

namespace Namotion.Interceptor.Registry.Tests;

/// <summary>
/// A write that chose its interceptors before another thread attached the subject, and whose value lands after the
/// attach read the property. Each test holds the write right before its value lands.
/// </summary>
public class WriteDuringAttachTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenFirstChildIsWrittenWhileTheParentAttaches_ThenChildIsAttached(bool hasContext)
    {
        // Arrange
        var (root, registry) = CreateRoot();
        var node = new RaceNode();
        var child = new RaceNode { Child = new RaceNode() };

        // Act
        await WriteDuringAsync(node, hasContext,
            gate => node.SetChildWithoutContext(child, gate), () => node.Child = child,
            () => root.Child = node);

        // Assert
        AssertAttached(registry, child, node);
        AssertAttached(registry, child.Child!, child);
        Assert.Equal(4, registry.KnownSubjects.Count);

        // Act
        root.Child = null;

        // Assert
        Assert.Same(root, Assert.Single(registry.KnownSubjects).Key);
        Assert.Equal(0, child.GetReferenceCount());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenChildIsReplacedWhileTheParentAttaches_ThenOnlyTheNewChildIsAttached(bool hasContext)
    {
        // Arrange
        var (root, registry) = CreateRoot();
        var oldChild = new RaceNode();
        var newChild = new RaceNode();
        var node = new RaceNode { Child = oldChild };

        // Act
        await WriteDuringAsync(node, hasContext,
            gate => node.SetChildWithoutContext(newChild, gate), () => node.Child = newChild,
            () => root.Child = node);

        // Assert
        AssertAttached(registry, newChild, node);
        AssertDetached(registry, oldChild);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenChildIsRemovedWhileTheParentAttaches_ThenItIsDetached(bool hasContext)
    {
        // Arrange
        var (root, registry) = CreateRoot();
        var child = new RaceNode();
        var node = new RaceNode { Child = child };

        // Act
        await WriteDuringAsync(node, hasContext,
            gate => node.SetChildWithoutContext(null, gate), () => node.Child = null,
            () => root.Child = node);

        // Assert
        AssertDetached(registry, child);
        Assert.Equal(2, registry.KnownSubjects.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenCollectionIsWrittenWhileTheParentAttaches_ThenItsItemsAreAttachedWithTheirIndex(bool hasContext)
    {
        // Arrange
        var (root, registry) = CreateRoot();
        var kept = new RaceNode();
        var removed = new RaceNode();
        var added = new RaceNode();
        var node = new RaceNode { Children = [removed, kept] };

        // Act
        await WriteDuringAsync(node, hasContext,
            gate => node.SetChildrenWithoutContext([kept, added], gate), () => node.Children = [kept, added],
            () => root.Child = node);

        // Assert
        AssertAttached(registry, kept, node, 0);
        AssertAttached(registry, added, node, 1);
        AssertDetached(registry, removed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenDictionaryIsWrittenWhileTheParentAttaches_ThenItsItemsAreAttachedWithTheirKey(bool hasContext)
    {
        // Arrange
        var (root, registry) = CreateRoot();
        var node = new RaceNode();
        var item = new RaceNode();

        // Act
        await WriteDuringAsync(node, hasContext,
            gate => node.SetChildrenByNameWithoutContext(new() { ["a"] = item }, gate), () => node.ChildrenByName = new() { ["a"] = item },
            () => root.Child = node);

        // Assert
        AssertAttached(registry, item, node, "a");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenChildIsWrittenWhileTheParentIsAttachedToAContext_ThenChildIsAttached(bool hasContext)
    {
        // Arrange
        var context = CreateContext();
        var registry = context.GetService<ISubjectRegistry>();
        var node = new RaceNode();
        var child = new RaceNode();

        // Act
        await WriteDuringAsync(node, hasContext,
            gate => node.SetChildWithoutContext(child, gate), () => node.Child = child,
            () => ((IInterceptorSubject)node).Context.AddFallbackContext(context));

        // Assert
        AssertAttached(registry, child, node);
    }

    [Fact]
    public async Task WhenChildIsWrittenAfterTheAttachOfARootReadItsProperties_ThenChildIsAttached()
    {
        // Arrange: the attach has read the properties of the root and attaches its first child when the value lands.
        var context = CreateContext();
        var registry = context.GetService<ISubjectRegistry>();
        var firstChild = new RaceNode();
        var child = new RaceNode();
        var root = new RaceNode { Children = [firstChild] };
        var reached = new TaskCompletionSource<Thread>();
        var release = new TaskCompletionSource();
        var write = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() =>
            root.SetChildWithoutContext(child, () =>
            {
                reached.SetResult(Thread.CurrentThread);
                release.Task.Wait(TestTimeouts.Default);
            }));
        var writer = await reached.Task.WaitAsync(TestTimeouts.Default);
        context.OnAttach(firstChild, isAfterInheritance: false, () =>
        {
            // The write either misses the attach and completes, or waits for the lifecycle lock that this thread holds.
            release.SetResult();
            Assert.True(SpinWait.SpinUntil(
                () => write.IsCompleted ||
                      (root.Child == child && writer.ThreadState.HasFlag(ThreadState.WaitSleepJoin)),
                TestTimeouts.Default));
        });

        // Act
        ((IInterceptorSubject)root).Context.AddFallbackContext(context);
        await write.WaitAsync(TestTimeouts.Default);

        // Assert
        AssertAttached(registry, child, root);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenChildIsWrittenBeforeAChildThatHoldsTheRootAttachesIt_ThenTheOldChildIsDetached(bool hasNewChild)
    {
        // Arrange: the holder attaches the root as its child, which reads its properties again while the write waits.
        var context = CreateContext();
        var registry = context.GetService<ISubjectRegistry>();
        var oldChild = new RaceNode();
        var newChild = hasNewChild ? new RaceNode() : null;
        var root = new RaceNode { Child = oldChild };
        var holder = new RaceNode { Child = root };
        root.Children = [holder];
        var write = Task.CompletedTask;
        context.OnAttach(oldChild, isAfterInheritance: true, () =>
            write = StartWriteThatWaitsForTheLock(() => root.Child = newChild, () => root.Child == newChild));

        // Act
        ((IInterceptorSubject)root).Context.AddFallbackContext(context);
        await write.WaitAsync(TestTimeouts.Default);

        // Assert
        AssertDetached(registry, oldChild);
        Assert.Equal(hasNewChild ? 3 : 2, registry.KnownSubjects.Count);
        if (newChild is not null)
        {
            AssertAttached(registry, newChild, root);
        }
    }

    [Fact]
    public async Task WhenChildIsWrittenAgainAfterAHandlerWroteItAndAChildAttachedTheRoot_ThenOnlyTheLastChildIsAttached()
    {
        // Arrange: a handler replaces the first child, the holder attaches the root again and the last write waits.
        var context = CreateContext();
        var registry = context.GetService<ISubjectRegistry>();
        var firstChild = new RaceNode();
        var secondChild = new RaceNode();
        var lastChild = new RaceNode();
        var lastItem = new RaceNode();
        var root = new RaceNode { Child = firstChild };
        root.Children = [new RaceNode { Child = root }, lastItem];
        var write = Task.CompletedTask;
        context.OnAttach(firstChild, isAfterInheritance: true, () => root.Child = secondChild);
        context.OnAttach(lastItem, isAfterInheritance: true, () =>
            write = StartWriteThatWaitsForTheLock(() => root.Child = lastChild, () => root.Child == lastChild));

        // Act
        ((IInterceptorSubject)root).Context.AddFallbackContext(context);
        await write.WaitAsync(TestTimeouts.Default);

        // Assert
        AssertAttached(registry, lastChild, root);
        AssertDetached(registry, firstChild);
        AssertDetached(registry, secondChild);
    }

    [Fact]
    public async Task WhenChildIsWrittenBeforeItsAttachedParentIsAttachedToAContextAsWell_ThenTheOldChildIsDetached()
    {
        // Arrange
        var context = CreateContext();
        var registry = context.GetService<ISubjectRegistry>();
        var root = new RaceNode(context);
        var oldChild = new RaceNode();
        var newChild = new RaceNode();
        var node = new RaceNode { Child = oldChild };
        root.Child = node;
        var trigger = new RaceNode();
        var write = Task.CompletedTask;
        context.OnAttach(trigger, isAfterInheritance: true, () =>
        {
            write = StartWriteThatWaitsForTheLock(() => node.Child = newChild, () => node.Child == newChild);
            ((IInterceptorSubject)node).Context.AddFallbackContext(context);
        });

        // Act
        root.Children = [trigger];
        await write.WaitAsync(TestTimeouts.Default);

        // Assert
        AssertAttached(registry, newChild, node);
        AssertDetached(registry, oldChild);
    }

    [Fact]
    public async Task WhenAChildThatASecondAttachFindsReleasesItsParent_ThenNoneOfThemStaysAttached()
    {
        // Arrange: the second attach finds the value of the waiting write and attaches the new child.
        var context = CreateContext();
        var registry = context.GetService<ISubjectRegistry>();
        var root = new RaceNode(context);
        var newChild = new RaceNode();
        var node = new RaceNode();
        root.Child = node;
        var trigger = new RaceNode();
        var write = Task.CompletedTask;
        context.OnAttach(newChild, isAfterInheritance: true, () => root.Child = null);
        context.OnAttach(trigger, isAfterInheritance: true, () =>
        {
            write = StartWriteThatWaitsForTheLock(() => node.Child = newChild, () => node.Child == newChild);
            ((IInterceptorSubject)node).Context.AddFallbackContext(context);
        });

        // Act
        root.Children = [trigger];
        await write.WaitAsync(TestTimeouts.Default);

        // Assert
        AssertDetached(registry, node);
        AssertDetached(registry, newChild);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenChildIsWrittenWhileTheParentAttachesAndDetaches_ThenChildIsDetached(bool hasContext)
    {
        // Arrange
        var (root, registry) = CreateRoot();
        var node = new RaceNode();
        var child = new RaceNode();

        // Act
        await WriteDuringAsync(node, hasContext,
            gate => node.SetChildWithoutContext(child, gate), () => node.Child = child,
            () =>
            {
                root.Child = node;
                root.Child = null;
            });

        // Assert
        AssertDetached(registry, child);
        Assert.Same(root, Assert.Single(registry.KnownSubjects).Key);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenChildIsWrittenWhileTheParentMovesToAnotherGraph_ThenChildIsAttachedThere(bool isValueStored)
    {
        // Arrange
        var (root, registry) = CreateRoot();
        var (otherRoot, otherRegistry) = CreateRoot();
        var node = new RaceNode();
        var child = new RaceNode();
        root.Child = node;

        // Act
        await WriteDuringAsync(node, hasContext: true,
            _ => { }, () => node.Child = child,
            () =>
            {
                root.Child = null;
                otherRoot.Child = node;
            },
            isValueStored);

        // Assert
        Assert.Null(registry.TryGetRegisteredSubject(child));
        AssertAttached(otherRegistry, child, node);
    }

    [Fact]
    public void WhenHandlerWritesTheFirstChildBeforeTheSubjectInheritsTheContext_ThenChildIsAttached()
    {
        // Arrange
        var node = new RaceNode();
        var child = new RaceNode();
        var context = CreateContext();
        context.OnAttach(node, isAfterInheritance: false, () => node.Child = child);
        var root = new RaceNode(context);

        // Act
        root.Child = node;

        // Assert
        AssertAttached(context.GetService<ISubjectRegistry>(), child, node);
    }

    [Fact]
    public async Task WhenAttachingTheMissedChildThrows_ThenTheWriteThrowsAndDerivedPropertiesAreRecalculated()
    {
        // Arrange
        var context = CreateContext();
        var root = new RaceNode(context);
        var node = new RaceNode();
        var child = new RaceNode();
        context.OnAttach(child, isAfterInheritance: false, () => throw new InvalidOperationException("handler"));
        var values = new List<bool>();
        using var subscription = SubscribeToChanges(root, node, nameof(RaceNode.HasChild), values);

        // Act
        var exception = await Record.ExceptionAsync(() => WriteDuringAsync(node, hasContext: false,
            gate => node.SetChildWithoutContext(child, gate), () => { },
            () => root.Child = node));

        // Assert
        Assert.Equal("handler", Assert.IsType<InvalidOperationException>(exception).Message);
        Assert.Equal([true], values);
    }

    [Fact]
    public void WhenHandlerOfAMissedChildWritesAProperty_ThenItsChangeIsDeliveredOnceOutsideTheLock()
    {
        // Arrange
        var context = CreateContext();
        var lifecycle = context.TryGetLifecycleInterceptor()!;
        var root = new RaceNode(context);
        var node = new RaceNode();
        var child = new RaceNode();
        context.OnAttach(child, isAfterInheritance: true, () => child.Name = "handler");
        var deliveries = new List<(string? Name, bool IsLockFree)>();
        using var subscription = context
            .GetPropertyChangeObservable(Scheduler.Immediate)
            .Where(change => change.Property == new PropertyReference(child, nameof(RaceNode.Name)))
            .Subscribe(change => deliveries.Add((
                change.GetNewValue<string?>(),
                DedicatedThreadTestHelpers
                    .RunOnDedicatedThreadAsync(() => lifecycle.TryRunWhileAttached(root, () => { }))
                    .Wait(TestTimeouts.Default))));

        // Act
        node.SetChildWithoutContext(child, () => root.Child = node);
        child.Name = "later";

        // Assert
        Assert.Equal([("handler", true), ("later", true)], deliveries);
    }

    [Fact]
    public void WhenObserverOfAChangeQueuedByAMissedWriteThrows_ThenTheWriteThrows()
    {
        // Arrange
        var context = CreateContext();
        var root = new RaceNode(context);
        var node = new RaceNode();
        var child = new RaceNode();
        context.OnAttach(child, isAfterInheritance: true, () => child.Name = "handler");
        using var subscription = context
            .GetPropertyChangeObservable(Scheduler.Immediate)
            .Where(change => change.Property == new PropertyReference(child, nameof(RaceNode.Name)))
            .Subscribe(_ => throw new InvalidOperationException("observer"));

        // Act
        var exception = Assert.Throws<InvalidOperationException>(() => node.SetChildWithoutContext(child, () => root.Child = node));

        // Assert
        Assert.Equal("observer", exception.Message);
        AssertAttached(context.GetService<ISubjectRegistry>(), child, node);
    }

    [Fact]
    public void WhenTheMissedWriteFailedAndAttachingItsChildThrows_ThenTheExceptionOfTheWriteIsThrown()
    {
        // Arrange
        var context = CreateContext();
        var root = new RaceNode(context);
        var node = new RaceNode();
        var child = new RaceNode();
        context.OnAttach(child, isAfterInheritance: false, () => throw new InvalidOperationException("handler"));
        ((IInterceptorSubject)node).Context.AddService(new BeforeStoreGate(() => root.Child = node));
        ((IInterceptorSubject)node).Context.AddService<IWriteInterceptor>(new AfterStoreGate(() => throw new InvalidOperationException("write")));

        // Act
        var exception = Assert.Throws<InvalidOperationException>(() => node.Child = child);

        // Assert
        Assert.Equal("write", exception.Message);
    }

    [Fact]
    public void WhenDerivedPropertyReadsTheRegistrationOfAMissedChild_ThenItIsRecalculatedAfterTheAttach()
    {
        // Arrange
        var context = CreateContext();
        var root = new RaceNode(context);
        var node = new RaceNode();
        var states = new List<string>();
        using var subscription = SubscribeToChanges(root, node, nameof(RaceNode.ChildState), states);

        // Act
        node.SetChildWithoutContext(new RaceNode(), () => root.Child = node);

        // Assert
        Assert.Equal(["registered"], states);
    }

    [Fact]
    public void WhenAGetterMakesAMissedWrite_ThenWhatTheHandlersOfTheChildReadIsNotADependencyOfTheGetter()
    {
        // Arrange
        var context = CreateContext();
        var holder = new GraphStateHolder(context);
        var root = new RaceNode(context);
        var source = new RaceNode(context) { Name = "old" };
        var child = new RaceNode();
        var namesInHandler = new List<string?>();
        var evaluations = 0;
        context.OnAttach(child, isAfterInheritance: true, () => namesInHandler.Add(source.Name));
        holder.Reader = new GraphStateReader
        {
            Read = () =>
            {
                if (evaluations++ == 0)
                {
                    var node = new RaceNode();
                    node.SetChildWithoutContext(child, () => root.Child = node);
                }

                return "value";
            }
        };

        // Act
        source.Name = "new";

        // Assert
        Assert.Equal(["old"], namesInHandler);
        Assert.Equal(1, evaluations);
    }

    private static IInterceptorSubjectContext CreateContext() =>
        InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry().WithParents();

    private static (RaceNode Root, ISubjectRegistry Registry) CreateRoot()
    {
        var context = CreateContext();
        return (new RaceNode(context), context.GetService<ISubjectRegistry>());
    }

    private static IDisposable SubscribeToChanges<TValue>(
        IInterceptorSubject root, IInterceptorSubject subject, string propertyName, List<TValue> values) =>
        root.Context
            .GetPropertyChangeObservable(Scheduler.Immediate)
            .Where(change => change.Property == new PropertyReference(subject, propertyName))
            .Subscribe(change => values.Add(change.GetNewValue<TValue>()));

    private static void AssertAttached(ISubjectRegistry registry, RaceNode child, RaceNode parent, object? index = null)
    {
        var registeredChild = registry.TryGetRegisteredSubject(child);
        Assert.NotNull(registeredChild);
        var registeredParent = Assert.Single(registeredChild.Parents);
        Assert.Same(parent, registeredParent.Property.Parent.Subject);
        Assert.Equal(index, registeredParent.Index);
        Assert.Contains(registeredParent.Property.Children, item => ReferenceEquals(item.Subject, child) && Equals(item.Index, index));
        Assert.Same(parent, Assert.Single(child.GetParents()).Property.Subject);
        Assert.Equal(1, child.GetReferenceCount());
        Assert.NotNull(((IInterceptorSubject)child).Context.TryGetLifecycleInterceptor());
    }

    private static void AssertDetached(ISubjectRegistry registry, RaceNode subject)
    {
        Assert.Null(registry.TryGetRegisteredSubject(subject));
        Assert.Equal(0, subject.GetReferenceCount());
    }

    /// <summary>
    /// Makes a write on another thread and returns when its value landed and it waits for the lifecycle lock, which
    /// the calling handler holds.
    /// </summary>
    private static Task StartWriteThatWaitsForTheLock(Action write, Func<bool> isStored)
    {
        Thread? writer = null;
        var task = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() =>
        {
            Volatile.Write(ref writer, Thread.CurrentThread);
            write();
        });
        Assert.True(SpinWait.SpinUntil(
            () => isStored() && Volatile.Read(ref writer)!.ThreadState.HasFlag(ThreadState.WaitSleepJoin), TestTimeouts.Default));
        return task;
    }

    /// <summary>
    /// Starts a write on another thread, holds it right before its value lands, runs <paramref name="during"/> and
    /// lets the write complete. Without a context, <paramref name="writeWithoutContext"/> runs the callback before the
    /// value lands; with one, an interceptor of the node's own context holds <paramref name="writeWithContext"/>, or, with
    /// <paramref name="isValueStored"/>, holds it after the value landed and before the lifecycle reconciles it.
    /// </summary>
    private static async Task WriteDuringAsync(
        RaceNode node, bool hasContext, Action<Action> writeWithoutContext, Action writeWithContext, Action during,
        bool isValueStored = false)
    {
        var reached = new TaskCompletionSource();
        var release = new TaskCompletionSource();
        var writerThreadId = 0;
        void Gate()
        {
            if (Environment.CurrentManagedThreadId == writerThreadId)
            {
                reached.TrySetResult();
                release.Task.Wait(TestTimeouts.Default);
            }
        }

        if (hasContext)
        {
            ((IInterceptorSubject)node).Context.AddService<IWriteInterceptor>(isValueStored ? new AfterStoreGate(Gate) : new BeforeStoreGate(Gate));
        }

        var write = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() =>
        {
            writerThreadId = Environment.CurrentManagedThreadId;
            if (hasContext)
            {
                writeWithContext();
            }
            else
            {
                writeWithoutContext(Gate);
            }
        });

        await reached.Task.WaitAsync(TestTimeouts.Default);
        during();
        release.SetResult();
        await write.WaitAsync(TestTimeouts.Default);
    }

    [RunsAfter(typeof(LifecycleInterceptor))]
    private sealed class AfterStoreGate(Action afterStore) : IWriteInterceptor
    {
        public void WriteProperty<TProperty>(ref PropertyWriteContext<TProperty> context, WriteInterceptionDelegate<TProperty> next)
        {
            next(ref context);
            afterStore();
        }
    }

    private sealed class BeforeStoreGate(Action beforeStore) : IWriteInterceptor
    {
        public void WriteProperty<TProperty>(ref PropertyWriteContext<TProperty> context, WriteInterceptionDelegate<TProperty> next)
        {
            beforeStore();
            next(ref context);
        }
    }
}
