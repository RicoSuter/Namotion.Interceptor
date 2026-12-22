using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using HomeBlaze.Components.Abstractions.Pages;
using Namotion.Interceptor;

namespace HomeBlaze.Host.Services.Navigation.Building;

/// <summary>
/// The nodes of the previous tree and those created in this build, by what they show, so that a node that shows the same
/// is one instance, also where a subject is shown at several places; and the children of each folder of the previous
/// tree by subject.
/// </summary>
/// <remarks>Not thread-safe: one build at a time.</remarks>
internal sealed class NavigationNodeCache
{
    private readonly Dictionary<NodeKey, NavigationNode> _nodesByKey = [];
    private readonly Dictionary<IInterceptorSubject, ImmutableArray<NavigationNode>> _previousChildren =
        new(ReferenceEqualityComparer.Instance);
    private readonly Stack<ImmutableArray<NavigationNode>> _pendingNodes = new();

    /// <summary>Adds the nodes of <paramref name="previous"/>, a tree of the root of this build.</summary>
    public void IndexPreviousTree(NavigationTree previous)
    {
        _previousChildren[previous.Root!] = previous.Items;
        _pendingNodes.Push(previous.Items);
        while (_pendingNodes.TryPop(out var nodes))
        {
            foreach (var node in nodes)
            {
                _nodesByKey.TryAdd(new NodeKey(node), node);

                // A subject's children are one array wherever it is expanded, so each array is indexed once.
                if (!node.Children.IsEmpty && _previousChildren.TryAdd(node.Item.Subject, node.Children))
                {
                    _pendingNodes.Push(node.Children);
                }
            }
        }
    }

    /// <summary>Gets the node that shows <paramref name="candidate"/> with <paramref name="children"/>.</summary>
    public NavigationNode GetNode(in NavigationCandidate candidate, ImmutableArray<NavigationNode> children)
    {
        var key = new NodeKey(candidate, children);
        if (_nodesByKey.TryGetValue(key, out var node))
        {
            return node;
        }

        node = new NavigationNode(
            new NavigationItem
            {
                Subject = candidate.Subject,
                Title = candidate.Title,
                Icon = candidate.Icon,
                Path = candidate.Path,
                IsPage = candidate.IsPage,
                IsFolder = candidate.IsFolder,
                HasNavigationBarPages = candidate.HasNavigationBarPages,
                Location = candidate.Location,
                Alignment = candidate.Alignment
            },
            children);
        _nodesByKey.Add(key, node);
        return node;
    }

    /// <summary>
    /// Gets the node that shows what <paramref name="source"/> shows, with these flags and <paramref name="children"/>
    /// instead of its own: a node of the previous tree or of this build, else <paramref name="source"/> itself when they are
    /// its own.
    /// </summary>
    public NavigationNode GetNode(
        NavigationNode source, bool isFolder, bool hasNavigationBarPages, ImmutableArray<NavigationNode> children)
    {
        var item = GetItem(source.Item, isFolder, hasNavigationBarPages);
        var node = ReferenceEquals(item, source.Item) && children == source.Children ? source : new NavigationNode(item, children);
        var key = new NodeKey(node);
        if (_nodesByKey.TryGetValue(key, out var existing))
        {
            return existing;
        }

        _nodesByKey.Add(key, node);
        return node;
    }

    /// <summary>Gets <paramref name="source"/> when it has these flags, else a copy with them.</summary>
    public static NavigationItem GetItem(NavigationItem source, bool isFolder, bool hasNavigationBarPages)
        => source.IsFolder == isFolder && source.HasNavigationBarPages == hasNavigationBarPages
            ? source
            : new NavigationItem
            {
                Subject = source.Subject,
                Title = source.Title,
                Icon = source.Icon,
                Path = source.Path,
                IsPage = source.IsPage,
                IsFolder = isFolder,
                HasNavigationBarPages = hasNavigationBarPages,
                Location = source.Location,
                Alignment = source.Alignment
            };

    /// <summary>Whether both items show the same.</summary>
    public static bool IsShownAlike(NavigationItem item, NavigationItem other)
        => ReferenceEquals(item, other) || new NodeKey(item, []).Equals(new NodeKey(other, []));

    /// <summary>
    /// Gets the children of <paramref name="parent"/> when they are <paramref name="nodes"/>: those of the previous tree,
    /// else <paramref name="source"/> when it holds the same, else new ones.
    /// </summary>
    public ImmutableArray<NavigationNode> GetChildren(
        IInterceptorSubject parent, List<NavigationNode> nodes, ImmutableArray<NavigationNode> source)
        => _previousChildren.TryGetValue(parent, out var previous) && IsSameSequence(previous, nodes) ? previous
            : IsSameSequence(source, nodes) ? source
            : [.. nodes];

    /// <summary>
    /// Gets the children of <paramref name="parent"/>: its children in the previous tree when they are
    /// <paramref name="nodes"/>.
    /// </summary>
    public ImmutableArray<NavigationNode> GetChildren(IInterceptorSubject parent, List<NavigationNode> nodes)
    {
        if (_previousChildren.TryGetValue(parent, out var previous) && IsSameSequence(previous, nodes))
        {
            return previous;
        }

        return nodes.Count == 0 ? ImmutableArray<NavigationNode>.Empty : [.. nodes];
    }

    /// <summary>Clears what a build holds, so that the cache keeps no subject of the graph alive.</summary>
    public void Clear()
    {
        _nodesByKey.Clear();
        _previousChildren.Clear();
        _pendingNodes.Clear();
    }

    /// <summary>Whether <paramref name="current"/> holds the instances of <paramref name="previous"/> in its order.</summary>
    public static bool IsSameSequence<T>(ImmutableArray<T> previous, List<T> current) where T : class
    {
        if (previous.Length != current.Count)
        {
            return false;
        }

        for (var index = 0; index < previous.Length; index++)
        {
            if (!ReferenceEquals(previous[index], current[index]))
            {
                return false;
            }
        }

        return true;
    }

    // What a node shows, with its children by reference.
    private readonly record struct NodeKey(
        IInterceptorSubject Subject,
        string Title,
        string Icon,
        string Path,
        bool IsPage,
        bool IsFolder,
        bool HasNavigationBarPages,
        NavigationLocation Location,
        AppBarAlignment Alignment,
        ImmutableArray<NavigationNode> Children)
    {
        public NodeKey(NavigationNode node)
            : this(node.Item, node.Children)
        {
        }

        public NodeKey(in NavigationCandidate candidate, ImmutableArray<NavigationNode> children)
            : this(candidate.Subject, candidate.Title, candidate.Icon, candidate.Path, candidate.IsPage,
                candidate.IsFolder, candidate.HasNavigationBarPages, candidate.Location, candidate.Alignment, children)
        {
        }

        public NodeKey(NavigationItem item, ImmutableArray<NavigationNode> children)
            : this(item.Subject, item.Title, item.Icon, item.Path, item.IsPage, item.IsFolder,
                item.HasNavigationBarPages, item.Location, item.Alignment, children)
        {
        }

        public bool Equals(NodeKey other)
            => ReferenceEquals(Subject, other.Subject) && Title == other.Title && Icon == other.Icon &&
               Path == other.Path && IsPage == other.IsPage && IsFolder == other.IsFolder &&
               HasNavigationBarPages == other.HasNavigationBarPages && Location == other.Location &&
               Alignment == other.Alignment && Children == other.Children;

        public override int GetHashCode() => HashCode.Combine(RuntimeHelpers.GetHashCode(Subject), Path, Title);
    }
}
