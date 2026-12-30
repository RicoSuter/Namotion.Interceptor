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

    [Fact]
    public async Task WhenChildIsWrittenWhileTheParentMovesToAnotherGraph_ThenChildIsAttachedThere()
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
            });

        // Assert
        AssertDetached(registry, child, expectedReferenceCount: 1);
        AssertAttached(otherRegistry, child, node);
    }

    [Fact]
    public async Task WhenChildIsWrittenWhileTheParentDetaches_ThenChildIsDetached()
    {
        // Arrange
        var (root, registry) = CreateRoot();
        var oldChild = new RaceNode();
        var node = new RaceNode { Child = oldChild };
        var child = new RaceNode();
        root.Child = node;

        // Act
        await WriteDuringAsync(node, hasContext: true,
            _ => { }, () => node.Child = child,
            () => root.Child = null);

        // Assert
        AssertDetached(registry, child);
        AssertDetached(registry, oldChild);
        Assert.Same(root, Assert.Single(registry.KnownSubjects).Key);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenSourceOfDerivedPropertyIsWrittenWhileTheSubjectAttaches_ThenTheChangeIsPublished(bool hasContext)
    {
        // Arrange
        var (root, _) = CreateRoot();
        var node = new RaceNode { Name = "a" };
        var labels = new List<string>();
        using var subscription = SubscribeToChanges(root, node, nameof(RaceNode.Label), labels);

        // Act
        await WriteDuringAsync(node, hasContext,
            gate => node.SetNameWithoutContext("b", gate), () => node.Name = "b",
            () => root.Child = node);

        // Assert
        Assert.Equal("Label of b", Assert.Single(labels));
    }

    [Fact]
    public void WhenHandlerWritesTheFirstChildBeforeTheSubjectInheritsTheContext_ThenChildIsAttached()
    {
        // Arrange
        var node = new RaceNode();
        var child = new RaceNode();
        var context = CreateContext();
        context.AddService(new BeforeInheritanceHandler(node, () => node.Child = child));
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
        context.AddService(new BeforeInheritanceHandler(child, () => throw new InvalidOperationException("handler")));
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

    private static void AssertDetached(ISubjectRegistry registry, RaceNode subject, int expectedReferenceCount = 0)
    {
        Assert.Null(registry.TryGetRegisteredSubject(subject));
        Assert.Equal(expectedReferenceCount, subject.GetReferenceCount());
    }

    /// <summary>
    /// Starts a write on another thread, holds it right before its value lands, runs <paramref name="during"/> and
    /// lets the write complete. Without a context, <paramref name="writeWithoutContext"/> runs the callback before the
    /// value lands; with one, an interceptor of the node's own context holds <paramref name="writeWithContext"/>.
    /// </summary>
    private static async Task WriteDuringAsync(
        RaceNode node, bool hasContext, Action<Action> writeWithoutContext, Action writeWithContext, Action during)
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
            ((IInterceptorSubject)node).Context.AddService(new BeforeStoreGate(Gate));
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

    [RunsAfter(typeof(SubjectRegistry))]
    [RunsBefore(typeof(ContextInheritanceHandler))]
    private sealed class BeforeInheritanceHandler(IInterceptorSubject subject, Action action) : ILifecycleHandler
    {
        public void HandleLifecycleChange(SubjectLifecycleChange change)
        {
            if (change.IsContextAttach && ReferenceEquals(change.Subject, subject))
            {
                action();
            }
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
