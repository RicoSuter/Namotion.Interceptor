using System.Collections.Immutable;
using HomeBlaze.Components.Abstractions.Pages;
using HomeBlaze.Services;
using HomeBlaze.Services.Components;
using HomeBlaze.Services.Metadata;
using HomeBlaze.Storage.Abstractions.Metadata;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor;

namespace HomeBlaze.Host.Services.Navigation.Building;

/// <summary>
/// Builds the navigation tree of a root from its <see cref="NavigationStructure"/>, which it walks again only when it is
/// not current for the root and the versions of the build. Every build reads the title, icon, location and alignment of
/// each entry and the child order of each folder again, so that nothing read from an intercepted property is kept. A
/// read of an entry that throws gives its default and is logged once until a build reads the subject without failing.
/// </summary>
/// <remarks>Not thread-safe: one build at a time.</remarks>
internal sealed class NavigationTreeBuilder
{
    private readonly NavigationStructure _structure;
    private readonly NavigationEntryReader _reader;
    private readonly NavigationLocations _locations;
    private readonly NavigationNodeCache _nodeCache = new();
    private int _structureBuildCount;

    // Per node of the structure in this build: its children once built, and whether they are being built.
    private NodeState[] _nodeStates = new NodeState[64];
    private int _nodeStateCount;
    private readonly List<NodeFrame> _nodeFrames = [];
    private int _nodeFrameCount;
    private readonly List<NavigationCandidate> _candidates = [];

    private readonly HashSet<IInterceptorSubject> _appBarVisited = new(ReferenceEqualityComparer.Instance);
    private readonly List<NavigationItem> _appBarItems = [];
    private readonly Stack<(ImmutableArray<NavigationNode> Nodes, int Position)> _appBarStack = new();

    public NavigationTreeBuilder(
        SubjectComponentRegistry componentRegistry, SubjectPathResolver pathResolver, ILogger logger)
    {
        _structure = new NavigationStructure(componentRegistry, pathResolver);
        _reader = new NavigationEntryReader(pathResolver, logger);
        _locations = new NavigationLocations(_structure, _reader);
    }

    /// <summary>Gets the number of walks over the graph.</summary>
    internal int StructureBuildCount => Volatile.Read(ref _structureBuildCount);

    /// <summary>
    /// Builds the tree of <paramref name="root"/>, walking the graph only when the root, <paramref name="pathsVersion"/>
    /// or <paramref name="structureVersion"/> differ from the last walk or that version is odd. Returns
    /// <paramref name="previous"/> when it is of the same root and shows the same, and keeps each node of it that shows
    /// the same.
    /// </summary>
    /// <param name="root">The root.</param>
    /// <param name="previous">The last tree.</param>
    /// <param name="pathsVersion">The paths version, read before the build.</param>
    /// <param name="structureVersion">The registry's structure version, read before the build.</param>
    public NavigationTree Build(
        IInterceptorSubject root, NavigationTree previous, long pathsVersion, long structureVersion)
    {
        try
        {
            if (!_structure.IsCurrent(root, pathsVersion, structureVersion))
            {
                Interlocked.Increment(ref _structureBuildCount);
                _structure.Build(root, pathsVersion, structureVersion);
            }

            var isSameRoot = ReferenceEquals(previous.Root, root);
            if (isSameRoot)
            {
                _nodeCache.IndexPreviousTree(previous);
            }

            _locations.Reset();
            _nodeStateCount = _structure.NodeCount;
            if (_nodeStates.Length < _nodeStateCount)
            {
                _nodeStates = new NodeState[Math.Max(_nodeStateCount, _nodeStates.Length * 2)];
            }

            var items = BuildItems();

            // After the last read of an entry.
            _reader.CompleteBuild();
            if (isSameRoot && items == previous.Items)
            {
                return previous;
            }

            var appBarItems = CollectAppBarItems(root, items, isSameRoot ? previous.AppBarItems : default);
            return new NavigationTree(root, items, appBarItems);
        }
        finally
        {
            Reset();
        }
    }

    /// <summary>Drops the structure, so that the next build walks the graph again.</summary>
    public void InvalidateStructure() => _structure.Invalidate();

    // Clears what a build holds, also when it threw, so that only the structure keeps subjects of the graph alive.
    private void Reset()
    {
        Array.Clear(_nodeStates, 0, _nodeStateCount);
        _nodeStateCount = 0;
        for (var index = 0; index < _nodeFrameCount; index++)
        {
            _nodeFrames[index].Clear();
        }

        _nodeFrameCount = 0;
        _candidates.Clear();
        _nodeCache.Clear();
        _appBarVisited.Clear();
        _appBarItems.Clear();
        _appBarStack.Clear();
        _reader.Reset();
    }

    private ImmutableArray<NavigationNode> BuildItems()
    {
        PushNodeFrame(NavigationStructure.RootNode);
        while (true)
        {
            var frame = _nodeFrames[_nodeFrameCount - 1];
            if (frame.Position < frame.Candidates.Length)
            {
                var candidate = frame.Candidates[frame.Position];
                var children = ImmutableArray<NavigationNode>.Empty;
                if (candidate.IsFolder)
                {
                    var state = _nodeStates[candidate.Node];
                    if (!state.Children.IsDefault)
                    {
                        children = state.Children;
                    }
                    else if (!state.IsExpanding)
                    {
                        PushNodeFrame(candidate.Node);
                        continue;
                    }
                }

                frame.Nodes.Add(_nodeCache.GetNode(candidate, children));
                frame.Position++;
            }
            else
            {
                ref var state = ref _nodeStates[frame.Node];
                var children = _nodeCache.GetChildren(_structure.GetNode(frame.Node).Subject, frame.Nodes);
                state.Children = children;
                state.IsExpanding = false;
                frame.Clear();
                if (--_nodeFrameCount == 0)
                {
                    return children;
                }
            }
        }
    }

    private void PushNodeFrame(int node)
    {
        if (_nodeFrameCount == _nodeFrames.Count)
        {
            _nodeFrames.Add(new NodeFrame());
        }

        var frame = _nodeFrames[_nodeFrameCount++];
        _nodeStates[node].IsExpanding = true;
        frame.Node = node;
        frame.Candidates = CollectCandidates(node);
    }

    // The children of the node that become entries, in navigation order.
    private NavigationCandidate[] CollectCandidates(int node)
    {
        foreach (var child in _structure.GetChildren(node))
        {
            if (!child.IsListed)
            {
                continue;
            }

            ref readonly var childNode = ref _structure.GetNode(child.Node);
            var subject = childNode.Subject;
            _candidates.Add(new NavigationCandidate(
                child.Node,
                child.Key,
                subject,
                _reader.ReadTitle(subject, child.Key),
                _reader.ReadIconName(subject),
                child.Path!,
                childNode.IsPage,
                childNode.HasPages,
                childNode.HasPages && _locations.HasNavigationBarPages(child.Node),
                _locations.GetLocation(child.Node),
                _reader.ReadAlignment(subject)));
        }

        var childOrder = _structure.GetNode(node).Subject is IMetadataContainer container ? container.ChildOrder : [];
        var ordered = ChildOrdering.Order(_candidates, childOrder, static candidate => candidate.Key);
        var candidates = ordered as NavigationCandidate[] ?? ordered.ToArray();
        _candidates.Clear();
        return candidates;
    }

    private ImmutableArray<NavigationItem> CollectAppBarItems(
        IInterceptorSubject root, ImmutableArray<NavigationNode> items, ImmutableArray<NavigationItem> previous)
    {
        _appBarVisited.Add(root);
        _appBarStack.Push((items, 0));
        while (_appBarStack.TryPop(out var entry))
        {
            var (nodes, position) = entry;
            while (position < nodes.Length)
            {
                var node = nodes[position++];
                var item = node.Item;
                if (!_appBarVisited.Add(item.Subject))
                {
                    continue;
                }

                if (item is { IsPage: true, Location: NavigationLocation.AppBar })
                {
                    _appBarItems.Add(item);
                }

                if (!node.Children.IsEmpty)
                {
                    _appBarStack.Push((nodes, position));
                    _appBarStack.Push((node.Children, 0));
                    break;
                }
            }
        }

        if (!previous.IsDefault && NavigationNodeCache.IsSameSequence(previous, _appBarItems))
        {
            return previous;
        }

        return [.. _appBarItems];
    }

    private struct NodeState
    {
        public bool IsExpanding;
        public ImmutableArray<NavigationNode> Children;
    }

    private sealed class NodeFrame
    {
        public int Node;
        public NavigationCandidate[] Candidates = [];
        public int Position;
        public readonly List<NavigationNode> Nodes = [];

        public void Clear()
        {
            Candidates = [];
            Position = 0;
            Nodes.Clear();
        }
    }
}
