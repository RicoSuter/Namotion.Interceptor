using System.Runtime.CompilerServices;
using Namotion.Interceptor.Interceptors;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Tests.Models;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Lifecycle;
using Namotion.Interceptor.Tracking.Parent;

namespace Namotion.Interceptor.Registry.Tests;

/// <summary>
/// A lifecycle handler of a child writes a property of a subject whose children attach now, or detaches that subject.
/// The attach read the properties before the first handler ran, and a root is attached only after its children.
/// </summary>
public class HandlerWriteDuringAttachTests
{
    private readonly IInterceptorSubjectContext _context =
        InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry().WithParents();

    private readonly List<string> _events = [];

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void WhenHandlerWritesAPropertyWhoseChildIsAttached_ThenTheOldChildIsDetachedAndTheNewOneAttached(
        bool isAfterInheritance, bool hasNewChild)
    {
        // Arrange
        var oldChild = new RaceNode();
        var newChild = hasNewChild ? new RaceNode() : null;
        var item = new RaceNode();
        var root = new RaceNode { Child = oldChild, Children = [item] };
        _context.OnAttach(item, isAfterInheritance, () => root.Child = newChild);

        // Act
        Attach(root);

        // Assert
        AssertGraph(root, (item, 0), (newChild, null));
        Assert.Equal(0, oldChild.GetReferenceCount());
        AssertNothingIsLeftAfterDetach(root);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void WhenHandlerWritesAPropertyWhoseChildAttachesLater_ThenTheOldChildIsDetachedAndTheNewOneAttached(
        bool isAfterInheritance, bool hasNewChild)
    {
        // Arrange
        var child = new RaceNode();
        var oldItem = new RaceNode();
        var newItem = hasNewChild ? new RaceNode() : null;
        var root = new RaceNode { Child = child, Children = [oldItem] };
        _context.OnAttach(child, isAfterInheritance, () => root.Children = newItem is null ? null : [newItem]);

        // Act
        Attach(root);

        // Assert
        AssertGraph(root, (child, null), (newItem, 0));
        Assert.Equal(0, oldItem.GetReferenceCount());
        AssertNothingIsLeftAfterDetach(root);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhenHandlerOfTheLastItemRemovesTheFirst_ThenTheFirstIsDetachedAndTheOthersMove(bool isAfterInheritance)
    {
        // Arrange
        RaceNode[] items = [new(), new(), new()];
        var root = new RaceNode { Children = items };
        _context.OnAttach(items[2], isAfterInheritance, () => root.Children = [items[1], items[2]]);

        // Act
        Attach(root);

        // Assert
        AssertGraph(root, (items[1], 0), (items[2], 1));
        Assert.Equal(0, items[0].GetReferenceCount());
        AssertNothingIsLeftAfterDetach(root);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void WhenHandlerOfAChildReplacesThatChild_ThenItIsDetachedAndTheNewOneAttached(bool isAfterInheritance, bool hasNewChild)
    {
        // Arrange
        var oldChild = new RaceNode();
        var newChild = hasNewChild ? new RaceNode() : null;
        var root = new RaceNode { Child = oldChild };
        _context.OnAttach(oldChild, isAfterInheritance, () => root.Child = newChild);

        // Act
        Attach(root);

        // Assert
        AssertGraph(root, (newChild, null));
        Assert.Equal(0, oldChild.GetReferenceCount());
        AssertNothingIsLeftAfterDetach(root);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhenAChildThatHoldsTheRootAttachesItAfterTheWrite_ThenTheOldChildrenAreDetachedAndTheNewOneAttached(bool hasNewChild)
    {
        // Arrange: the descent into the holder attaches the root, which reads its properties again after the write.
        var firstItem = new RaceNode();
        var root = new RaceNode();
        var holder = new RaceNode { Child = root };
        var oldChild = new RaceNode();
        var oldItem = new RaceNode();
        var newChild = hasNewChild ? new RaceNode() : null;
        root.Child = oldChild;
        root.Children = [firstItem, holder, oldItem];
        _context.OnAttach(firstItem, isAfterInheritance: true, () =>
        {
            root.Child = newChild;
            root.Children = [holder, firstItem];
        });

        // Act
        Attach(root);

        // Assert
        AssertGraph(root, (holder, 0), (firstItem, 1), (newChild, null));
        Assert.Equal(0, oldChild.GetReferenceCount());
        Assert.Equal(0, oldItem.GetReferenceCount());
    }

    [Fact]
    public void WhenHandlerWritesAChildAndMovesTheRootToAnotherGraph_ThenTheChildIsAttachedOnlyThere()
    {
        // Arrange
        var otherContext = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry().WithParents();
        var newItem = new RaceNode();
        var child = new RaceNode();
        var root = new RaceNode { Child = child };
        _context.OnAttach(child, isAfterInheritance: true, () =>
        {
            root.Children = [newItem];
            Detach(root);
            ((IInterceptorSubject)root).Context.AddFallbackContext(otherContext);
        });

        // Act
        Attach(root);

        // Assert
        Assert.Null(_context.GetService<ISubjectRegistry>().TryGetRegisteredSubject(newItem));
        Assert.NotNull(otherContext.GetService<ISubjectRegistry>().TryGetRegisteredSubject(newItem));
        Assert.Equal(1, newItem.GetReferenceCount());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void WhenHandlerWritesAPropertyOfANestedSubjectWhoseChildAttachesLater_ThenTheOldChildIsNotAttached(
        bool isAfterInheritance, bool hasNewChild)
    {
        // Arrange
        var child = new RaceNode();
        var oldItem = new RaceNode();
        var newItem = hasNewChild ? new RaceNode() : null;
        var node = new RaceNode { Child = child, Children = [oldItem] };
        var root = new RaceNode(_context);
        _context.OnAttach(child, isAfterInheritance, () => node.Children = newItem is null ? null : [newItem]);

        // Act
        root.Child = node;

        // Assert
        AssertKnown(newItem is null ? [root, node, child] : [root, node, child, newItem]);
        Assert.Equal(0, oldItem.GetReferenceCount());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhenHandlerReleasesASubjectWhoseChildrenAttach_ThenNoneOfThemStaysAttached(bool isAfterInheritance)
    {
        // Arrange
        var child = new RaceNode();
        var item = new RaceNode();
        var node = new RaceNode { Child = child, Children = [item] };
        var parent = new RaceNode { Child = node };
        var root = new RaceNode(_context);
        var states = new Dictionary<IInterceptorSubject, int>();
        _context.AddService<ILifecycleHandler>(new BeforeInheritanceHandler(change =>
            states[change.Subject] = states.GetValueOrDefault(change.Subject) + (change.IsContextAttach ? 1 : change.IsContextDetach ? -1 : 0)));
        _context.OnAttach(child, isAfterInheritance, () => parent.Child = null);

        // Act
        root.Child = parent;

        // Assert
        AssertKnown(root, parent);
        var lifecycle = _context.TryGetLifecycleInterceptor()!;
        Assert.All([node, child, item], subject =>
        {
            Assert.False(lifecycle.TryRunWhileAttached(subject, () => { }));
            Assert.Equal(0, subject.GetReferenceCount());
            Assert.Equal(0, states.GetValueOrDefault(subject));
        });
    }

    [Fact]
    public void WhenHandlerReleasesASubjectAfterAnotherWrite_ThenNoneOfItsChildrenStaysAttached()
    {
        // Arrange
        var child = new RaceNode();
        var named = new RaceNode();
        RaceNode[] items = [new(), new()];
        var node = new RaceNode { Child = child, Children = items };
        var parent = new RaceNode { Child = node };
        var root = new RaceNode(_context);
        _context.OnAttach(child, isAfterInheritance: true, () => node.ChildrenByName = new() { ["key"] = named });
        _context.OnAttach(items[0], isAfterInheritance: true, () => parent.Child = null);

        // Act
        root.Child = parent;

        // Assert
        AssertKnown(root, parent);
        Assert.All([node, child, named, .. items], subject => Assert.Equal(0, subject.GetReferenceCount()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhenHandlerDetachesTheRootWhoseChildrenAttach_ThenNoneOfThemStaysAttached(bool isAfterInheritance)
    {
        // Arrange
        var child = new RaceNode();
        var item = new RaceNode();
        var root = new RaceNode { Child = child, Children = [item] };
        _context.OnAttach(child, isAfterInheritance, () => Detach(root));

        // Act
        Attach(root);

        // Assert
        var lifecycle = _context.TryGetLifecycleInterceptor()!;
        Assert.All([root, child, item], subject =>
        {
            Assert.False(lifecycle.TryRunWhileAttached(subject, () => { }));
            Assert.Equal(0, subject.GetReferenceCount());
        });
    }

    [Fact]
    public void WhenHandlerWritesACollectionAfterAnotherWrite_ThenOnlyItsPresentItemsAreAttached()
    {
        // Arrange
        var child = new RaceNode();
        var named = new RaceNode();
        RaceNode[] items = [new(), new(), new()];
        var root = new RaceNode { Child = child, Children = items };
        _context.OnAttach(child, isAfterInheritance: true, () => root.ChildrenByName = new() { ["key"] = named });
        _context.OnAttach(items[0], isAfterInheritance: true, () => root.Children = [items[2], items[0]]);

        // Act
        Attach(root);

        // Assert
        AssertGraph(root, (child, null), (named, "key"), (items[2], 0), (items[0], 1));
        Assert.Equal(0, items[1].GetReferenceCount());
        AssertNothingIsLeftAfterDetach(root);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhenHandlerOfAChildRemovesThatChildFromANestedSubject_ThenItIsDetached(bool isAfterInheritance)
    {
        // Arrange
        var child = new RaceNode();
        var node = new RaceNode { Child = child };
        var root = new RaceNode(_context);
        _context.OnAttach(child, isAfterInheritance, () => node.Child = null);

        // Act
        root.Child = node;

        // Assert
        AssertKnown(root, node);
        Assert.Equal(0, child.GetReferenceCount());
        Assert.Null(((IInterceptorSubject)child).Context.TryGetLifecycleInterceptor());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhenHandlerMovesAChildThatAttaches_ThenItKeepsNoContextOfTheOldParent(bool isAfterInheritance)
    {
        // Arrange
        var child = new RaceNode();
        var oldParent = new RaceNode { Child = child };
        var newParent = new RaceNode();
        var root = new RaceNode(_context) { Children = [newParent] };
        _context.OnAttach(child, isAfterInheritance, () =>
        {
            oldParent.Child = null;
            newParent.Child = child;
        });

        // Act
        root.Child = oldParent;

        // Assert
        AssertKnown(root, oldParent, newParent, child);
        Assert.Equal(1, child.GetReferenceCount());
        var childContext = (InterceptorSubjectContext)((IInterceptorSubject)child).Context;
        Assert.True(childContext.HasFallbackContext(((IInterceptorSubject)newParent).Context));
        Assert.False(childContext.HasFallbackContext(((IInterceptorSubject)oldParent).Context));
    }

    [Fact]
    public void WhenHandlerRemovesAnItemThatWouldReleaseItsParent_ThenTheItemIsNeverAttached()
    {
        // Arrange
        var child = new RaceNode();
        var item = new RaceNode();
        var node = new RaceNode { Child = child, Children = [item] };
        var parent = new RaceNode { Child = node };
        var root = new RaceNode(_context);
        _context.OnAttach(child, isAfterInheritance: true, () => node.Children = null);
        _context.OnAttach(item, isAfterInheritance: true, () => parent.Child = null);

        // Act
        root.Child = parent;

        // Assert
        AssertKnown(root, parent, node, child);
        Assert.Equal(0, item.GetReferenceCount());
    }

    [Fact]
    public void WhenHandlerWritesWhileItDetachedTheRoot_ThenTheChildThatAttachesLaterIsReplaced()
    {
        // Arrange
        var child = new RaceNode();
        var oldItem = new RaceNode();
        var newItem = new RaceNode();
        var root = new RaceNode { Child = child, Children = [oldItem] };
        var isDone = false;
        _context.OnAttach(child, isAfterInheritance: true, () =>
        {
            if (!isDone)
            {
                isDone = true;
                Detach(root);
                root.Children = [newItem];
                Attach(root);
            }
        });

        // Act
        Attach(root);

        // Assert
        AssertGraph(root, (child, null), (newItem, 0));
        Assert.Equal(0, oldItem.GetReferenceCount());
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void WhenHandlerReplacedAChildDuringAnAttach_ThenNothingKeepsTheOldChildAlive(bool isRootDetachedByNewChild, bool isAttachFailed)
    {
        // Arrange
        var newChild = new RaceNode();
        var item = new RaceNode();
        var root = new RaceNode { Children = [item] };
        _context.OnAttach(item, isAfterInheritance: true, () =>
        {
            root.Child = newChild;
            if (isAttachFailed)
            {
                throw new InvalidOperationException("handler");
            }
        });
        _context.OnAttach(newChild, isAfterInheritance: true, () =>
        {
            if (isRootDetachedByNewChild)
            {
                Detach(root);
            }
        });
        var oldChild = AddChild(root);

        // Act
        Assert.Equal(isAttachFailed, Record.Exception(() => Attach(root)) is InvalidOperationException);
        Detach(root);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        // Assert
        Assert.False(oldChild.IsAlive);
        GC.KeepAlive(_context);
    }

    // Not inlined, so no local of the test keeps the child alive.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference AddChild(RaceNode root)
    {
        root.Child = new RaceNode();
        return new WeakReference(root.Child);
    }

    [Fact]
    public void WhenHandlerReplacesAChild_ThenEverySubjectIsAttachedAndDetachedOnce()
    {
        // Arrange
        var oldChild = new RaceNode();
        var newChild = new RaceNode();
        var item = new RaceNode();
        var root = new RaceNode { Child = oldChild, Children = [item] };
        var names = new Dictionary<IInterceptorSubject, string> { [root] = "root", [oldChild] = "old", [newChild] = "new", [item] = "item" };
        _context.AddService<ILifecycleHandler>(new BeforeInheritanceHandler(change => _events.Add(
            $"{names[change.Subject]} {(change.IsContextAttach ? "attached" : "detached")} {change.ReferenceCount}")));
        _context.OnAttach(item, isAfterInheritance: true, () => root.Child = newChild);

        // Act
        Attach(root);

        // Assert
        Assert.Equal(["old attached 1", "item attached 1", "old detached 0", "new attached 1", "root attached 0"], _events);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhenHandlerRemovesADetachedItemFromItsRoot_ThenTheItemsDetachedBeforeAreNotAttachedAgain(bool isAfterInheritance)
    {
        // Arrange
        var first = new RaceNode();
        var last = new RaceNode();
        var root = new RaceNode { Children = [first, last] };
        void Handle(SubjectLifecycleChange change)
        {
            if (change.IsContextDetach && ReferenceEquals(change.Subject, last))
            {
                root.Children = [first];
            }
        }

        _context.AddService<ILifecycleHandler>(isAfterInheritance ? new AfterInheritanceHandler(Handle) : new BeforeInheritanceHandler(Handle));
        Attach(root);

        // Act
        Detach(root);

        // Assert
        Assert.Empty(_context.GetService<ISubjectRegistry>().KnownSubjects);
        Assert.Equal(0, first.GetReferenceCount());
    }

    [Fact]
    public void WhenAReadWritesAPropertyThatTheAttachHasRead_ThenOnlyTheNewChildIsAttached()
    {
        // Arrange
        var oldChild = new RaceNode();
        var newChild = new RaceNode();
        var root = new RaceNode { Child = oldChild };
        var isChildRead = false;
        _context.AddService<IReadInterceptor>(new ReadInterceptor(property =>
        {
            if (!ReferenceEquals(property.Subject, root))
            {
                return;
            }

            if (property.Name == nameof(RaceNode.Child))
            {
                isChildRead = true;
            }
            else if (isChildRead && property.Name == nameof(RaceNode.Children))
            {
                isChildRead = false;
                root.Child = newChild;
            }
        }));

        // Act
        Attach(root);

        // Assert
        AssertGraph(root, (newChild, null));
        Assert.Equal(0, oldChild.GetReferenceCount());
        AssertNothingIsLeftAfterDetach(root);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhenHandlerRemovesTheContextOfARootWhileItsChildrenAttach_ThenTheRegistryIsEmpty(bool isWrittenWhenTheRootAttaches)
    {
        // Arrange
        var newItem = new RaceNode();
        var root = new RaceNode { Child = new RaceNode(), Children = [new RaceNode()] };
        var balances = new Dictionary<IInterceptorSubject, int>();
        var isRemoved = false;
        var lifecycle = _context.GetService<LifecycleInterceptor>();
        lifecycle.SubjectDetaching += change => balances[change.Subject]--;
        lifecycle.SubjectAttached += change =>
        {
            balances[change.Subject] = balances.GetValueOrDefault(change.Subject) + 1;
            if (!isRemoved)
            {
                isRemoved = true;
                Detach(root);
            }
            else if (isWrittenWhenTheRootAttaches && ReferenceEquals(change.Subject, root))
            {
                root.Children = [newItem];
            }
        };

        // Act
        Attach(root);

        // Assert
        AssertKnown();
        Assert.Equal(isWrittenWhenTheRootAttaches, balances.ContainsKey(newItem));
        Assert.Contains(root, balances.Keys);
        Assert.All(balances.Values, balance => Assert.Equal(0, balance));
        Assert.Equal(0, newItem.GetReferenceCount());
    }

    private void Attach(RaceNode root) => ((IInterceptorSubject)root).Context.AddFallbackContext(_context);

    private void Detach(RaceNode root) => ((IInterceptorSubject)root).Context.RemoveFallbackContext(_context);

    private void AssertGraph(RaceNode root, params (RaceNode? Subject, object? Index)[] expectedChildren)
    {
        var registry = _context.GetService<ISubjectRegistry>();
        var children = expectedChildren.Where(child => child.Subject is not null).ToArray();
        Assert.Equal(children.Length + 1, registry.KnownSubjects.Count);
        foreach (var (subject, index) in children)
        {
            var parent = Assert.Single(registry.TryGetRegisteredSubject(subject!)!.Parents);
            Assert.Same(root, parent.Property.Parent.Subject);
            Assert.Equal(index, parent.Index);
            Assert.Equal(1, subject!.GetReferenceCount());
            Assert.NotNull(((IInterceptorSubject)subject!).Context.TryGetLifecycleInterceptor());
        }
    }

    private void AssertKnown(params RaceNode[] subjects) =>
        Assert.Equal(subjects.ToHashSet<IInterceptorSubject>(), _context.GetService<ISubjectRegistry>().KnownSubjects.Keys.ToHashSet());

    private void AssertNothingIsLeftAfterDetach(RaceNode root)
    {
        Detach(root);
        Assert.Empty(_context.GetService<ISubjectRegistry>().KnownSubjects);
    }

    private sealed class ReadInterceptor(Action<PropertyReference> onRead) : IReadInterceptor
    {
        public TProperty ReadProperty<TProperty>(ref PropertyReadContext<TProperty> context, ReadInterceptionDelegate<TProperty> next)
        {
            var value = next(ref context);
            onRead(context.Property);
            return value;
        }
    }
}
