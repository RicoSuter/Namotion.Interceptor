using System.Runtime.CompilerServices;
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
    public void WhenHandlerWritesAndAttachesTheRootAgainAndANestedHandlerWrites_ThenOnlyTheLastChildIsAttached()
    {
        // Arrange
        var first = new RaceNode();
        var second = new RaceNode();
        var last = new RaceNode();
        var root = new RaceNode { Child = first };
        _context.OnAttach(second, isAfterInheritance: true, () => root.Child = last);
        _context.OnAttach(first, isAfterInheritance: true, () =>
        {
            root.Child = second;
            Detach(root);
            Attach(root);
        });

        // Act
        Attach(root);

        // Assert
        AssertGraph(root, (last, null));
        Assert.Equal(0, first.GetReferenceCount());
        Assert.Equal(0, second.GetReferenceCount());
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
    [InlineData(false, false)]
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
        Assert.Equal(["old attached 1", "item attached 1", "root attached 0", "old detached 0", "new attached 1"], _events);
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
}
