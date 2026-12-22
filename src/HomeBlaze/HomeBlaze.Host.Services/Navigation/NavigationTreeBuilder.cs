using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HomeBlaze.Abstractions;
using HomeBlaze.Components.Abstractions.Attributes;
using HomeBlaze.Components.Abstractions.Pages;
using HomeBlaze.Services;
using HomeBlaze.Services.Components;
using HomeBlaze.Services.Metadata;
using HomeBlaze.Storage.Abstractions.Metadata;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;

namespace HomeBlaze.Host.Services.Navigation;

/// <summary>
/// Builds the navigation tree of a root in one walk over the graph below it. Reads the location of a subject only when
/// it is a page or has a page below it, and the title and icon only of a subject that becomes a node. A read of a
/// subject that throws gives its default and is logged once until a build reads the subject without failing.
/// </summary>
/// <remarks>Not thread-safe: one build at a time.</remarks>
internal sealed class NavigationTreeBuilder
{
    private readonly SubjectComponentRegistry _componentRegistry;
    private readonly SubjectPathResolver _pathResolver;
    private readonly ILogger _logger;

    private readonly Dictionary<Type, TypeFlags> _typeFlags = [];

    // The subjects whose navigation failed to read in the last completed build, and in this build.
    private HashSet<IInterceptorSubject> _failedSubjects = new(ReferenceEqualityComparer.Instance);
    private HashSet<IInterceptorSubject> _failingSubjects = new(ReferenceEqualityComparer.Instance);

    // Every browsable subject the build reached, and the root, by its position in _states.
    private readonly Dictionary<IInterceptorSubject, int> _stateIndexes = new(ReferenceEqualityComparer.Instance);
    private SubjectState[] _states = new SubjectState[256];
    private int _stateCount;

    // Tarjan's strongly connected components: the frames of the walk, the children each frame visits, in segments in
    // the order of the frames, and the subjects of the components that are not complete yet.
    private WalkFrame[] _walkFrames = new WalkFrame[64];
    private int _walkFrameCount;
    private readonly List<int> _walkChildren = [];
    private readonly List<int> _componentStack = [];
    private int _walkOrder;

    private readonly List<NodeFrame> _nodeFrames = [];
    private int _nodeFrameCount;
    private readonly List<Candidate> _candidates = [];

    // The nodes of the previous tree and those this build created, by what they show, so that a subject shown at
    // several places is one instance there; and the children of each folder of the previous tree by subject.
    private readonly Dictionary<NodeKey, NavigationNode> _nodesByKey = [];
    private readonly Dictionary<IInterceptorSubject, ImmutableArray<NavigationNode>> _previousChildren =
        new(ReferenceEqualityComparer.Instance);
    private readonly Stack<ImmutableArray<NavigationNode>> _pendingNodes = new();

    private readonly HashSet<IInterceptorSubject> _appBarVisited = new(ReferenceEqualityComparer.Instance);
    private readonly List<NavigationItem> _appBarItems = [];
    private readonly Stack<(ImmutableArray<NavigationNode> Nodes, int Position)> _appBarStack = new();

    public NavigationTreeBuilder(
        SubjectComponentRegistry componentRegistry, SubjectPathResolver pathResolver, ILogger logger)
    {
        _componentRegistry = componentRegistry;
        _pathResolver = pathResolver;
        _logger = logger;
    }

    /// <summary>
    /// Builds the tree of <paramref name="root"/>. Returns <paramref name="previous"/> when it is of the same root and
    /// shows the same, and keeps each node of it that shows the same.
    /// </summary>
    public NavigationTree Build(IInterceptorSubject root, NavigationTree previous)
    {
        try
        {
            var isSameRoot = ReferenceEquals(previous.Root, root);
            if (isSameRoot)
            {
                IndexPreviousTree(previous);
            }

            var rootIndex = AddState(root, GetTypeFlags(root.GetType()));
            Walk(rootIndex, isSidebarWalk: false);
            var items = BuildItems(rootIndex);

            // After the last read of a subject: a failure is logged again only after a build that read the subject
            // without one.
            (_failedSubjects, _failingSubjects) = (_failingSubjects, _failedSubjects);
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

    // Clears what a build holds, also when it threw, so that the builder keeps no subject of the graph alive.
    private void Reset()
    {
        _typeFlags.Clear();
        _stateIndexes.Clear();
        Array.Clear(_states, 0, _stateCount);
        _stateCount = 0;
        _walkFrameCount = 0;
        _walkChildren.Clear();
        _componentStack.Clear();
        _walkOrder = 0;
        for (var index = 0; index < _nodeFrameCount; index++)
        {
            _nodeFrames[index].Clear();
        }

        _nodeFrameCount = 0;
        _candidates.Clear();
        _nodesByKey.Clear();
        _previousChildren.Clear();
        _pendingNodes.Clear();
        _appBarVisited.Clear();
        _appBarItems.Clear();
        _appBarStack.Clear();
        _failingSubjects.Clear();
    }

    private void IndexPreviousTree(NavigationTree previous)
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

    /// <summary>
    /// Computes for the subject at <paramref name="start"/> and every subject below it that this walk has not reached
    /// yet whether a page is below it; for a sidebar walk, whether one is reached only through subjects located in the
    /// sidebar. Exact in cycles: every subject of a strongly connected component reaches the same subjects.
    /// </summary>
    private void Walk(int start, bool isSidebarWalk)
    {
        Visit(start, isSidebarWalk);
        while (_walkFrameCount > 0)
        {
            ref var frame = ref _walkFrames[_walkFrameCount - 1];
            var parent = frame.State;
            if (frame.Next < frame.End)
            {
                var child = _walkChildren[frame.Next];
                if (GetWalkOrder(child, isSidebarWalk) == 0)
                {
                    // Visit may grow _walkFrames and _states, so frame is not used again in this iteration.
                    Visit(child, isSidebarWalk);
                    continue;
                }

                frame.Next++;
                ref var parentState = ref _states[parent];
                ref var childState = ref _states[child];
                if (childState.IsOnStack)
                {
                    parentState.LowLink = Math.Min(parentState.LowLink, childState.LowLink);
                }

                if (isSidebarWalk)
                {
                    parentState.HasSidebarPages |= childState.IsPage || childState.HasSidebarPages;
                }
                else
                {
                    parentState.HasPages |= childState.IsPage || childState.HasPages;
                }
            }
            else
            {
                CollectionsMarshal.SetCount(_walkChildren, frame.Start);
                _walkFrameCount--;
                if (_states[parent].LowLink == GetWalkOrder(parent, isSidebarWalk))
                {
                    CompleteComponent(parent, isSidebarWalk);
                }
            }
        }
    }

    private int GetWalkOrder(int index, bool isSidebarWalk)
        => isSidebarWalk ? _states[index].SidebarWalkOrder : _states[index].PageWalkOrder;

    private void Visit(int index, bool isSidebarWalk)
    {
        var order = ++_walkOrder;
        ref var state = ref _states[index];
        if (isSidebarWalk)
        {
            state.SidebarWalkOrder = order;
        }
        else
        {
            state.PageWalkOrder = order;
        }

        state.LowLink = order;
        state.IsOnStack = true;
        _componentStack.Add(index);

        var start = _walkChildren.Count;
        AddWalkChildren(_states[index].Subject, isSidebarWalk);

        if (_walkFrameCount == _walkFrames.Length)
        {
            Array.Resize(ref _walkFrames, _walkFrames.Length * 2);
        }

        _walkFrames[_walkFrameCount++] = new WalkFrame { State = index, Start = start, End = _walkChildren.Count, Next = start };
    }

    private void AddWalkChildren(IInterceptorSubject subject, bool isSidebarWalk)
    {
        var registered = subject.TryGetRegisteredSubject();
        if (registered is null)
        {
            return;
        }

        foreach (var property in registered.Properties)
        {
            if (!property.CanContainSubjects)
            {
                continue;
            }

            foreach (var childInfo in property.Children)
            {
                int index;
                if (isSidebarWalk)
                {
                    // Only subjects with a page below them, so that the location of no other subject is read.
                    if (!TryGetShownState(childInfo.Subject, out index) ||
                        GetLocation(index) != NavigationLocation.NavBar)
                    {
                        continue;
                    }
                }
                else
                {
                    index = GetOrAddBrowsableState(childInfo.Subject);
                    if (index < 0)
                    {
                        continue;
                    }
                }

                _walkChildren.Add(index);
            }
        }
    }

    private void CompleteComponent(int rootIndex, bool isSidebarWalk)
    {
        var stack = CollectionsMarshal.AsSpan(_componentStack);
        var start = stack.LastIndexOf(rootIndex);
        var members = stack[start..];

        var hasPages = false;
        foreach (var member in members)
        {
            hasPages |= isSidebarWalk ? _states[member].HasSidebarPages : _states[member].HasPages;
        }

        foreach (var member in members)
        {
            ref var state = ref _states[member];
            state.IsOnStack = false;
            if (isSidebarWalk)
            {
                state.HasSidebarPages = hasPages;
            }
            else
            {
                state.HasPages = hasPages;
            }
        }

        CollectionsMarshal.SetCount(_componentStack, start);
    }

    private ImmutableArray<NavigationNode> BuildItems(int rootIndex)
    {
        PushNodeFrame(rootIndex);
        while (true)
        {
            var frame = _nodeFrames[_nodeFrameCount - 1];
            if (frame.Position < frame.Candidates.Length)
            {
                var candidate = frame.Candidates[frame.Position];
                var children = ImmutableArray<NavigationNode>.Empty;
                if (candidate.IsFolder)
                {
                    var state = _states[candidate.State];
                    if (!state.Children.IsDefault)
                    {
                        children = state.Children;
                    }
                    else if (!state.IsExpanding)
                    {
                        PushNodeFrame(candidate.State);
                        continue;
                    }
                }

                frame.Nodes.Add(GetNode(candidate, children));
                frame.Position++;
            }
            else
            {
                ref var state = ref _states[frame.State];
                var children = ShareChildren(state.Subject, frame.Nodes);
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

    private void PushNodeFrame(int index)
    {
        if (_nodeFrameCount == _nodeFrames.Count)
        {
            _nodeFrames.Add(new NodeFrame());
        }

        var frame = _nodeFrames[_nodeFrameCount++];
        _states[index].IsExpanding = true;
        frame.State = index;
        frame.Candidates = CollectCandidates(_states[index].Subject);
    }

    // The children of the parent that become nodes, in navigation order.
    private Candidate[] CollectCandidates(IInterceptorSubject parent)
    {
        var registered = parent.TryGetRegisteredSubject();
        if (registered is not null)
        {
            foreach (var property in registered.Properties)
            {
                if (!property.CanContainSubjects)
                {
                    continue;
                }

                foreach (var childInfo in property.Children)
                {
                    var child = childInfo.Subject;
                    if (!TryGetShownState(child, out var index))
                    {
                        continue;
                    }

                    // A subject referenced more than once has one canonical path, and the menu keys its items by path.
                    var path = _pathResolver.GetPath(child, PathStyle.Canonical);
                    if (path is null || ContainsPath(path))
                    {
                        continue;
                    }

                    var key = childInfo.Index?.ToString() ?? property.Name;
                    var hasPages = _states[index].HasPages;
                    _candidates.Add(new Candidate(
                        index,
                        key,
                        child,
                        ReadTitle(child, key),
                        ReadIconName(child),
                        path,
                        _states[index].IsPage,
                        hasPages,
                        hasPages && HasSidebarPages(index),
                        GetLocation(index),
                        ReadAlignment(child)));
                }
            }
        }

        var childOrder = parent is IMetadataContainer container ? container.ChildOrder : [];
        var ordered = ChildOrdering.Order(_candidates, childOrder, static candidate => candidate.Key);
        var candidates = ordered as Candidate[] ?? ordered.ToArray();
        _candidates.Clear();
        return candidates;
    }

    private bool ContainsPath(string path)
    {
        foreach (var candidate in _candidates)
        {
            if (candidate.Path == path)
            {
                return true;
            }
        }

        return false;
    }

    private bool HasSidebarPages(int index)
    {
        if (_states[index].SidebarWalkOrder == 0)
        {
            Walk(index, isSidebarWalk: true);
        }

        return _states[index].HasSidebarPages;
    }

    private NavigationNode GetNode(in Candidate candidate, ImmutableArray<NavigationNode> children)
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

    private ImmutableArray<NavigationNode> ShareChildren(IInterceptorSubject parent, List<NavigationNode> nodes)
    {
        if (_previousChildren.TryGetValue(parent, out var previous) && IsSameSequence(previous, nodes))
        {
            return previous;
        }

        return nodes.Count == 0 ? ImmutableArray<NavigationNode>.Empty : [.. nodes];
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

        if (!previous.IsDefault && IsSameSequence(previous, _appBarItems))
        {
            return previous;
        }

        return [.. _appBarItems];
    }

    private static bool IsSameSequence<T>(ImmutableArray<T> previous, List<T> current) where T : class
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

    private TypeFlags GetTypeFlags(Type type)
    {
        if (!_typeFlags.TryGetValue(type, out var flags))
        {
            flags = new TypeFlags(
                BrowsableExtensions.IsBrowsable(type),
                _componentRegistry.HasComponent(type, SubjectComponentType.Page));
            _typeFlags.Add(type, flags);
        }

        return flags;
    }

    // The state of a browsable subject, added when the walk reaches it first; -1 for a subject that is not browsable.
    private int GetOrAddBrowsableState(IInterceptorSubject subject)
    {
        if (_stateIndexes.TryGetValue(subject, out var index))
        {
            return _states[index].IsBrowsable ? index : -1;
        }

        var typeFlags = GetTypeFlags(subject.GetType());
        return typeFlags.IsBrowsable ? AddState(subject, typeFlags) : -1;
    }

    // Whether the subject is browsable and a page or has a page below it. False for a subject attached after the walk.
    private bool TryGetShownState(IInterceptorSubject subject, out int index)
        => _stateIndexes.TryGetValue(subject, out index) &&
           _states[index] is { IsBrowsable: true } state &&
           (state.IsPage || state.HasPages);

    private int AddState(IInterceptorSubject subject, TypeFlags typeFlags)
    {
        if (_stateCount == _states.Length)
        {
            Array.Resize(ref _states, _states.Length * 2);
        }

        var index = _stateCount++;
        _states[index] = new SubjectState { Subject = subject, IsBrowsable = typeFlags.IsBrowsable, IsPage = typeFlags.IsPage };
        _stateIndexes.Add(subject, index);
        return index;
    }

    private NavigationLocation GetLocation(int index)
    {
        ref var state = ref _states[index];
        if (!state.IsLocationRead)
        {
            state.Location = ReadLocation(state.Subject);
            state.IsLocationRead = true;
        }

        return state.Location;
    }

    // A read runs code of the subject, so one that throws costs its entry only that value and not the whole tree. The
    // properties read before the throw stay followed, so that a change of one of them builds the entry again.
    private string ReadTitle(IInterceptorSubject subject, string key)
    {
        try
        {
            return subject.GetNavigationTitle(key);
        }
        catch (Exception exception)
        {
            OnReadFailed(subject, exception);
            return subject.GetDefaultNavigationTitle(key);
        }
    }

    private string ReadIconName(IInterceptorSubject subject)
    {
        try
        {
            return subject.GetNavigationIconName();
        }
        catch (Exception exception)
        {
            OnReadFailed(subject, exception);
            return SubjectNavigationExtensions.DefaultNavigationIconName;
        }
    }

    private NavigationLocation ReadLocation(IInterceptorSubject subject)
    {
        try
        {
            return subject.GetNavigationLocation();
        }
        catch (Exception exception)
        {
            OnReadFailed(subject, exception);
            return NavigationLocation.NavBar;
        }
    }

    private AppBarAlignment ReadAlignment(IInterceptorSubject subject)
    {
        try
        {
            return subject.GetAppBarAlignment();
        }
        catch (Exception exception)
        {
            OnReadFailed(subject, exception);
            return AppBarAlignment.Left;
        }
    }

    private void OnReadFailed(IInterceptorSubject subject, Exception exception)
    {
        if (_failingSubjects.Add(subject) && !_failedSubjects.Contains(subject))
        {
            _logger.LogWarning(exception,
                "Failed to read the navigation of {Path} ({SubjectType}), which shows with defaults until it can be read.",
                _pathResolver.GetPath(subject, PathStyle.Canonical), subject.GetType().Name);
        }
    }

    private struct SubjectState
    {
        public IInterceptorSubject Subject;
        public bool IsBrowsable;
        public bool IsPage;
        public bool HasPages;
        public bool HasSidebarPages;
        public bool IsLocationRead;
        public NavigationLocation Location;

        // The order in which each walk reached the subject, 0 before; and the walks' shared component bookkeeping.
        public int PageWalkOrder;
        public int SidebarWalkOrder;
        public int LowLink;
        public bool IsOnStack;

        public bool IsExpanding;
        public ImmutableArray<NavigationNode> Children;
    }

    private struct WalkFrame
    {
        public int State;
        public int Start;
        public int End;
        public int Next;
    }

    private sealed class NodeFrame
    {
        public int State;
        public Candidate[] Candidates = [];
        public int Position;
        public readonly List<NavigationNode> Nodes = [];

        public void Clear()
        {
            Candidates = [];
            Position = 0;
            Nodes.Clear();
        }
    }

    private readonly record struct TypeFlags(bool IsBrowsable, bool IsPage);

    private readonly record struct Candidate(
        int State,
        string Key,
        IInterceptorSubject Subject,
        string Title,
        string Icon,
        string Path,
        bool IsPage,
        bool IsFolder,
        bool HasNavigationBarPages,
        NavigationLocation Location,
        AppBarAlignment Alignment);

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

        public NodeKey(in Candidate candidate, ImmutableArray<NavigationNode> children)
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
