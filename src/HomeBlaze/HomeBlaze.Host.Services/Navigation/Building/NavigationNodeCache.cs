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
    private readonly struct NodeKey : IEquatable<NodeKey>
    {
        private readonly IInterceptorSubject _subject;
        private readonly string _title;
        private readonly string _icon;
        private readonly string _path;
        private readonly bool _isPage;
        private readonly bool _isFolder;
        private readonly bool _hasNavigationBarPages;
        private readonly NavigationLocation _location;
        private readonly AppBarAlignment _alignment;
        private readonly ImmutableArray<NavigationNode> _children;

        public NodeKey(NavigationNode node)
        {
            var item = node.Item;
            _subject = item.Subject;
            _title = item.Title;
            _icon = item.Icon;
            _path = item.Path;
            _isPage = item.IsPage;
            _isFolder = item.IsFolder;
            _hasNavigationBarPages = item.HasNavigationBarPages;
            _location = item.Location;
            _alignment = item.Alignment;
            _children = node.Children;
        }

        public NodeKey(in NavigationCandidate candidate, ImmutableArray<NavigationNode> children)
        {
            _subject = candidate.Subject;
            _title = candidate.Title;
            _icon = candidate.Icon;
            _path = candidate.Path;
            _isPage = candidate.IsPage;
            _isFolder = candidate.IsFolder;
            _hasNavigationBarPages = candidate.HasNavigationBarPages;
            _location = candidate.Location;
            _alignment = candidate.Alignment;
            _children = children;
        }

        public bool Equals(NodeKey other)
            => ReferenceEquals(_subject, other._subject) && _title == other._title && _icon == other._icon &&
               _path == other._path && _isPage == other._isPage && _isFolder == other._isFolder &&
               _hasNavigationBarPages == other._hasNavigationBarPages && _location == other._location &&
               _alignment == other._alignment && _children == other._children;

        public override bool Equals(object? obj) => obj is NodeKey other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(RuntimeHelpers.GetHashCode(_subject), _path, _title);
    }
}
