using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Tests.Models;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Lifecycle;
using Namotion.Interceptor.Tracking.Parent;

namespace Namotion.Interceptor.Registry.Tests;

/// <summary>
/// A lifecycle handler of a child writes a property of a root while the children of the root attach, which is before
/// the root itself is attached. The attach read the properties before the first handler ran.
/// </summary>
public class HandlerWriteDuringRootAttachTests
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
        bool isBehindDescent, bool hasNewChild)
    {
        // Arrange
        var oldChild = new RaceNode();
        var newChild = hasNewChild ? new RaceNode() : null;
        var item = new RaceNode();
        var root = new RaceNode { Child = oldChild, Children = [item] };
        OnAttach(item, isBehindDescent, () => root.Child = newChild);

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
        bool isBehindDescent, bool hasNewChild)
    {
        // Arrange
        var child = new RaceNode();
        var oldItem = new RaceNode();
        var newItem = hasNewChild ? new RaceNode() : null;
        var root = new RaceNode { Child = child, Children = [oldItem] };
        OnAttach(child, isBehindDescent, () => root.Children = newItem is null ? null : [newItem]);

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
    public void WhenHandlerOfTheLastItemRemovesTheFirst_ThenTheFirstIsDetachedAndTheOthersMove(bool isBehindDescent)
    {
        // Arrange
        RaceNode[] items = [new(), new(), new()];
        var root = new RaceNode { Children = items };
        OnAttach(items[2], isBehindDescent, () => root.Children = [items[1], items[2]]);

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
    public void WhenHandlerOfAChildReplacesThatChild_ThenItIsDetachedAndTheNewOneAttached(bool isBehindDescent, bool hasNewChild)
    {
        // Arrange
        var oldChild = new RaceNode();
        var newChild = hasNewChild ? new RaceNode() : null;
        var root = new RaceNode { Child = oldChild };
        OnAttach(oldChild, isBehindDescent, () => root.Child = newChild);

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
        OnAttach(firstItem, isBehindDescent: true, () =>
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
        OnAttach(child, isBehindDescent: true, () =>
        {
            root.Children = [newItem];
            ((IInterceptorSubject)root).Context.RemoveFallbackContext(_context);
            ((IInterceptorSubject)root).Context.AddFallbackContext(otherContext);
        });

        // Act
        Attach(root);

        // Assert
        Assert.Null(_context.GetService<ISubjectRegistry>().TryGetRegisteredSubject(newItem));
        Assert.NotNull(otherContext.GetService<ISubjectRegistry>().TryGetRegisteredSubject(newItem));
        Assert.Equal(1, newItem.GetReferenceCount());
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
        _context.AddService<ILifecycleHandler>(new BeforeDescentHandler(change => _events.Add(
            $"{names[change.Subject]} {(change.IsContextAttach ? "attached" : "detached")} {change.ReferenceCount}")));
        OnAttach(item, isBehindDescent: true, () => root.Child = newChild);

        // Act
        Attach(root);

        // Assert
        Assert.Equal(["old attached 1", "item attached 1", "root attached 0", "old detached 0", "new attached 1"], _events);
    }

    private void Attach(RaceNode root) => ((IInterceptorSubject)root).Context.AddFallbackContext(_context);

    private void OnAttach(RaceNode subject, bool isBehindDescent, Action action)
    {
        void Handle(SubjectLifecycleChange change)
        {
            if (change.IsContextAttach && ReferenceEquals(change.Subject, subject))
            {
                action();
            }
        }

        _context.AddService<ILifecycleHandler>(isBehindDescent ? new BehindDescentHandler(Handle) : new BeforeDescentHandler(Handle));
    }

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

    private void AssertNothingIsLeftAfterDetach(RaceNode root)
    {
        ((IInterceptorSubject)root).Context.RemoveFallbackContext(_context);
        Assert.Empty(_context.GetService<ISubjectRegistry>().KnownSubjects);
    }

    [RunsAfter(typeof(SubjectRegistry))]
    [RunsBefore(typeof(ContextInheritanceHandler))]
    private sealed class BeforeDescentHandler(Action<SubjectLifecycleChange> handle) : ILifecycleHandler
    {
        public void HandleLifecycleChange(SubjectLifecycleChange change) => handle(change);
    }

    [RunsAfter(typeof(ContextInheritanceHandler))]
    private sealed class BehindDescentHandler(Action<SubjectLifecycleChange> handle) : ILifecycleHandler
    {
        public void HandleLifecycleChange(SubjectLifecycleChange change) => handle(change);
    }
}
