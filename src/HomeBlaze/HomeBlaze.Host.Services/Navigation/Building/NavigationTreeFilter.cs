using System.Collections.Immutable;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components.Abstractions.Pages;
using Namotion.Interceptor;

namespace HomeBlaze.Host.Services.Navigation.Building;

/// <summary>
/// Filters a shared navigation tree for one viewer: builds the tree again from the entries the viewer may read, by the
/// rules of <see cref="NavigationTreeBuilder"/>, as if the others did not exist. One instance filters once, so that
/// nothing of one viewer can reach another.
/// </summary>
/// <remarks>
/// The tree is built again and not pruned, because a folder in a cycle is a leaf where the shared tree reached it first
/// through a folder that the viewer may not read.
/// </remarks>
internal sealed class NavigationTreeFilter
{
    private const int RootEntry = 0;

    private readonly IUserPermissions _permissions;
    private readonly Action<IInterceptorSubject, Exception> _onCheckFailed;

    // Every subject of the shared tree once, the root first, by its position in _entries.
    private readonly Dictionary<IInterceptorSubject, int> _entryIndexes = new(ReferenceEqualityComparer.Instance);
    private readonly List<Entry> _entries = [];

    private readonly NavigationReachability _pages = new();
    private readonly NavigationReachability _navigationBarPages = new();
    private readonly NavigationNodeCache _nodeCache = new();

    private NavigationTreeFilter(IUserPermissions permissions, Action<IInterceptorSubject, Exception> onCheckFailed)
    {
        _permissions = permissions;
        _onCheckFailed = onCheckFailed;
    }

    /// <summary>
    /// Gets <paramref name="tree"/> with the entries the viewer of <paramref name="permissions"/> may read. A subject
    /// whose check throws is left out and passed to <paramref name="onCheckFailed"/>. Returns the tree of
    /// <paramref name="previous"/>, the last result of the same viewer, when it shows the same, and keeps each node of it
    /// that shows the same; else the nodes of <paramref name="tree"/> that the viewer is shown as they are.
    /// </summary>
    /// <remarks>
    /// Asks about every entry each time, also when nothing is built again, because the reads of the permissions are what a
    /// render that calls this follows.
    /// </remarks>
    public static FilteredNavigationTree Filter(
        NavigationTree tree, FilteredNavigationTree previous, IUserPermissions permissions,
        Action<IInterceptorSubject, Exception> onCheckFailed)
    {
        if (tree.Root is null)
        {
            return new FilteredNavigationTree(tree, tree, []);
        }

        if (ReferenceEquals(tree, previous.SharedTree) && HasSameAnswers(previous.Answers, permissions, onCheckFailed))
        {
            return previous;
        }

        var filter = new NavigationTreeFilter(permissions, onCheckFailed);
        return new FilteredNavigationTree(tree, filter.Filter(tree, previous.Tree), filter.GetAnswers());
    }

    private static bool HasSameAnswers(
        ImmutableArray<(IInterceptorSubject Subject, bool IsReadable)> answers, IUserPermissions permissions,
        Action<IInterceptorSubject, Exception> onCheckFailed)
    {
        foreach (var (subject, isReadable) in answers)
        {
            if (IsReadable(subject, permissions, onCheckFailed) != isReadable)
            {
                return false;
            }
        }

        return true;
    }

    private ImmutableArray<(IInterceptorSubject Subject, bool IsReadable)> GetAnswers()
        => [.. _entries.Select(entry => (entry.Subject, entry.IsReadable))];

    private NavigationTree Filter(NavigationTree tree, NavigationTree previous)
    {
        var root = tree.Root!;
        var isSameRoot = ReferenceEquals(previous.Root, root);
        if (isSameRoot)
        {
            _nodeCache.IndexPreviousTree(previous);
        }

        AddEntries(root, tree.Items);
        var items = BuildItems();
        var appBarItems = GetAppBarItems(tree.AppBarItems, isSameRoot ? previous.AppBarItems : []);
        if (isSameRoot && items == previous.Items && appBarItems == previous.AppBarItems)
        {
            return previous;
        }

        return items == tree.Items && appBarItems == tree.AppBarItems
            ? tree
            : new NavigationTree(root, items, appBarItems);
    }

    // Every subject is asked about once, so that all of its places and flags follow from one answer.
    private void AddEntries(IInterceptorSubject root, ImmutableArray<NavigationNode> items)
    {
        _entryIndexes.Add(root, RootEntry);
        _entries.Add(new Entry(root, IsReadable(root, _permissions, _onCheckFailed)) { Children = items });

        var pending = new Stack<ImmutableArray<NavigationNode>>();
        pending.Push(items);
        while (pending.TryPop(out var nodes))
        {
            foreach (var node in nodes)
            {
                var item = node.Item;
                if (!_entryIndexes.TryGetValue(item.Subject, out var index))
                {
                    index = _entries.Count;
                    _entryIndexes.Add(item.Subject, index);
                    _entries.Add(new Entry(item.Subject, IsReadable(item.Subject, _permissions, _onCheckFailed)));
                }

                var entry = _entries[index];
                entry.IsPage = item.IsPage;
                entry.Location = item.Location;

                // A leaf that cuts a cycle has no children; the folder has them at another place of the tree.
                if (entry.Children.IsEmpty && !node.Children.IsEmpty)
                {
                    entry.Children = node.Children;
                    pending.Push(node.Children);
                }
            }
        }
    }

    private static bool IsReadable(
        IInterceptorSubject subject, IUserPermissions permissions, Action<IInterceptorSubject, Exception> onCheckFailed)
    {
        try
        {
            return permissions.CanRead(subject);
        }
        catch (Exception exception)
        {
            // An exception escaping here would end the circuit or fail the prerendering.
            onCheckFailed(subject, exception);
            return false;
        }
    }

    // As NavigationTreeBuilder builds its tree, without recursion.
    private ImmutableArray<NavigationNode> BuildItems()
    {
        var frames = new Stack<Frame>();
        frames.Push(new Frame(_entries[RootEntry]));
        while (true)
        {
            var frame = frames.Peek();
            var source = frame.Entry.Children;
            if (frame.Position < source.Length)
            {
                var node = source[frame.Position];
                var index = _entryIndexes[node.Item.Subject];
                var entry = _entries[index];
                var hasPages = HasPages(index);
                if (!entry.IsReadable || !(entry.IsPage || hasPages))
                {
                    frame.Position++;
                    continue;
                }

                if (hasPages && entry.BuiltChildren.IsDefault && !entry.IsExpanding)
                {
                    frames.Push(new Frame(entry));
                    continue;
                }

                var children = entry.BuiltChildren.IsDefault ? [] : entry.BuiltChildren;
                frame.Nodes.Add(_nodeCache.GetNode(node, hasPages, HasNavigationBarPages(index), children));
                frame.Position++;
            }
            else
            {
                var children = _nodeCache.GetChildren(frame.Entry.Subject, frame.Nodes, source);
                frame.Entry.BuiltChildren = children;
                frame.Entry.IsExpanding = false;
                frames.Pop();
                if (frames.Count == 0)
                {
                    return children;
                }
            }
        }
    }

    // The pages of the shared top bar that the viewer may read, in its order, also one that the viewer is shown at no
    // place of the sidebar tree because each of its folders is unreadable.
    private ImmutableArray<NavigationItem> GetAppBarItems(
        ImmutableArray<NavigationItem> source, ImmutableArray<NavigationItem> previous)
    {
        var items = new List<NavigationItem>(source.Length);
        foreach (var item in source)
        {
            var index = _entryIndexes[item.Subject];
            if (_entries[index].IsReadable)
            {
                var shownItem = NavigationNodeCache.GetItem(item, HasPages(index), HasNavigationBarPages(index));
                items.Add(previous.FirstOrDefault(other => NavigationNodeCache.IsShownAlike(other, shownItem)) ?? shownItem);
            }
        }

        if (NavigationNodeCache.IsSameSequence(previous, items))
        {
            return previous;
        }

        return NavigationNodeCache.IsSameSequence(source, items) ? source : [.. items];
    }

    private bool HasPages(int entry)
    {
        var edges = new ReadableEdges(this, isNavigationBarOnly: false);
        return _pages.HasPagesBelow(entry, ref edges);
    }

    private bool HasNavigationBarPages(int entry)
    {
        var edges = new ReadableEdges(this, isNavigationBarOnly: true);
        return _navigationBarPages.HasPagesBelow(entry, ref edges);
    }

    private sealed class Entry(IInterceptorSubject subject, bool isReadable)
    {
        public IInterceptorSubject Subject { get; } = subject;

        public bool IsReadable { get; } = isReadable;

        public bool IsPage { get; set; }

        public NavigationLocation Location { get; set; }

        // The children in the shared tree, and those the viewer is shown once they are built.
        public ImmutableArray<NavigationNode> Children { get; set; } = [];

        public ImmutableArray<NavigationNode> BuiltChildren { get; set; }

        public bool IsExpanding { get; set; }
    }

    private sealed class Frame
    {
        public Frame(Entry entry)
        {
            Entry = entry;
            entry.IsExpanding = true;
        }

        public Entry Entry { get; }

        public int Position { get; set; }

        public List<NavigationNode> Nodes { get; } = [];
    }

    // Only children the viewer may read count, so that a folder never tells of a page the viewer is not shown.
    private readonly struct ReadableEdges : INavigationReachabilityEdges
    {
        private readonly NavigationTreeFilter _filter;
        private readonly bool _isNavigationBarOnly;

        public ReadableEdges(NavigationTreeFilter filter, bool isNavigationBarOnly)
        {
            _filter = filter;
            _isNavigationBarOnly = isNavigationBarOnly;
        }

        public void AddChildren(int node, List<int> children)
        {
            foreach (var child in _filter._entries[node].Children)
            {
                var index = _filter._entryIndexes[child.Item.Subject];
                var entry = _filter._entries[index];
                if (entry.IsReadable && (!_isNavigationBarOnly || entry.Location == NavigationLocation.NavBar))
                {
                    children.Add(index);
                }
            }
        }

        public bool IsPage(int node) => _filter._entries[node].IsPage;
    }
}
