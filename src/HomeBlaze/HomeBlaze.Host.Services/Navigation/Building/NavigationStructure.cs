using System.Runtime.InteropServices;
using HomeBlaze.Abstractions;
using HomeBlaze.Components.Abstractions.Attributes;
using HomeBlaze.Services;
using HomeBlaze.Services.Components;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;

namespace HomeBlaze.Host.Services.Navigation.Building;

/// <summary>
/// The structure of the navigation of a root: the root and every browsable subject below it that is a page or has a page
/// below it, each with its children that are such subjects. Built in one walk over the whole graph that reads no
/// intercepted property but the paths version, and current while the root, the paths version and an even structure
/// version are those of that walk.
/// </summary>
/// <remarks>Not thread-safe: one build at a time.</remarks>
internal sealed class NavigationStructure
{
    /// <summary>The index of the root's node.</summary>
    public const int RootNode = 0;

    private readonly SubjectComponentRegistry _componentRegistry;
    private readonly SubjectPathResolver _pathResolver;

    // What the structure is current for; no root while it is not current.
    private IInterceptorSubject? _root;
    private long _pathsVersion;
    private long _structureVersion;

    private NavigationStructureNode[] _nodes = new NavigationStructureNode[64];
    private int _nodeCount;
    private NavigationStructureChild[] _children = new NavigationStructureChild[64];
    private int _childCount;

    // The walk, cleared after it so that only the nodes keep subjects of the graph: every browsable subject it reached,
    // and the root, by its position in _states.
    private readonly Dictionary<Type, TypeFlags> _typeFlags = [];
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

    private readonly HashSet<string> _listedPaths = [];

    public NavigationStructure(SubjectComponentRegistry componentRegistry, SubjectPathResolver pathResolver)
    {
        _componentRegistry = componentRegistry;
        _pathResolver = pathResolver;
    }

    /// <summary>Gets the number of nodes.</summary>
    public int NodeCount => _nodeCount;

    /// <summary>Gets the node at <paramref name="node"/>.</summary>
    public ref readonly NavigationStructureNode GetNode(int node) => ref _nodes[node];

    /// <summary>Gets the children of the node at <paramref name="node"/>.</summary>
    public ReadOnlySpan<NavigationStructureChild> GetChildren(int node)
    {
        ref readonly var entry = ref _nodes[node];
        return new ReadOnlySpan<NavigationStructureChild>(_children, entry.ChildrenStart, entry.ChildrenCount);
    }

    /// <summary>
    /// Whether the structure is of <paramref name="root"/> and was walked at these versions, of which the structure
    /// version is even.
    /// </summary>
    public bool IsCurrent(IInterceptorSubject root, long pathsVersion, long structureVersion)
        => ReferenceEquals(_root, root) && _pathsVersion == pathsVersion && _structureVersion == structureVersion;

    /// <summary>Marks the structure as not current, so that the next build walks the graph again.</summary>
    public void Invalidate() => _root = null;

    /// <summary>
    /// Walks the graph below <paramref name="root"/>. The structure is current afterwards when
    /// <paramref name="structureVersion"/> is even, the version read before the walk.
    /// </summary>
    public void Build(IInterceptorSubject root, long pathsVersion, long structureVersion)
    {
        Invalidate();
        Array.Clear(_nodes, 0, _nodeCount);
        _nodeCount = 0;
        Array.Clear(_children, 0, _childCount);
        _childCount = 0;

        try
        {
            var rootState = AddState(root, GetTypeFlags(root.GetType()));
            Walk(rootState);
            AddNodes(rootState);
        }
        finally
        {
            ResetWalk();
        }

        if ((structureVersion & 1) == 0)
        {
            _root = root;
            _pathsVersion = pathsVersion;
            _structureVersion = structureVersion;
        }
    }

    private void ResetWalk()
    {
        _typeFlags.Clear();
        _stateIndexes.Clear();
        Array.Clear(_states, 0, _stateCount);
        _stateCount = 0;
        _walkFrameCount = 0;
        _walkChildren.Clear();
        _componentStack.Clear();
        _walkOrder = 0;
        _listedPaths.Clear();
    }

    /// <summary>
    /// Computes for the subject at <paramref name="start"/> and every subject below it whether a page is below it.
    /// Exact in cycles: every subject of a strongly connected component reaches the same subjects.
    /// </summary>
    private void Walk(int start)
    {
        Visit(start);
        while (_walkFrameCount > 0)
        {
            ref var frame = ref _walkFrames[_walkFrameCount - 1];
            var parent = frame.State;
            if (frame.Next < frame.End)
            {
                var child = _walkChildren[frame.Next];
                if (_states[child].WalkOrder == 0)
                {
                    // Visit may grow _walkFrames and _states, so frame is not used again in this iteration.
                    Visit(child);
                    continue;
                }

                frame.Next++;
                ref var parentState = ref _states[parent];
                ref var childState = ref _states[child];
                if (childState.IsOnStack)
                {
                    parentState.LowLink = Math.Min(parentState.LowLink, childState.LowLink);
                }

                parentState.HasPages |= childState.IsPage || childState.HasPages;
            }
            else
            {
                CollectionsMarshal.SetCount(_walkChildren, frame.Start);
                _walkFrameCount--;
                if (_states[parent].LowLink == _states[parent].WalkOrder)
                {
                    CompleteComponent(parent);
                }
            }
        }
    }

    private void Visit(int index)
    {
        var order = ++_walkOrder;
        ref var state = ref _states[index];
        state.WalkOrder = order;
        state.LowLink = order;
        state.IsOnStack = true;
        _componentStack.Add(index);

        var start = _walkChildren.Count;
        AddWalkChildren(_states[index].Subject);

        if (_walkFrameCount == _walkFrames.Length)
        {
            Array.Resize(ref _walkFrames, _walkFrames.Length * 2);
        }

        _walkFrames[_walkFrameCount++] = new WalkFrame { State = index, Start = start, End = _walkChildren.Count, Next = start };
    }

    private void AddWalkChildren(IInterceptorSubject subject)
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
                var index = GetOrAddBrowsableState(childInfo.Subject);
                if (index >= 0)
                {
                    _walkChildren.Add(index);
                }
            }
        }
    }

    private void CompleteComponent(int rootIndex)
    {
        var stack = CollectionsMarshal.AsSpan(_componentStack);
        var start = stack.LastIndexOf(rootIndex);
        var members = stack[start..];

        var hasPages = false;
        foreach (var member in members)
        {
            hasPages |= _states[member].HasPages;
        }

        foreach (var member in members)
        {
            ref var state = ref _states[member];
            state.IsOnStack = false;
            state.HasPages = hasPages;
        }

        CollectionsMarshal.SetCount(_componentStack, start);
    }

    // The root first, then breadth first every subject that is a page or has a page below it, with its children.
    private void AddNodes(int rootState)
    {
        GetOrAddNode(rootState);
        for (var node = 0; node < _nodeCount; node++)
        {
            // Only a subject with a page below it has children that are pages or have pages.
            if (_nodes[node].HasPages)
            {
                AddChildren(node);
            }
        }
    }

    private void AddChildren(int node)
    {
        var start = _childCount;
        var registered = _nodes[node].Subject.TryGetRegisteredSubject();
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

                    // Also false for a subject attached after the walk.
                    if (!_stateIndexes.TryGetValue(child, out var state) ||
                        _states[state] is not { IsBrowsable: true } childState ||
                        !(childState.IsPage || childState.HasPages))
                    {
                        continue;
                    }

                    // A subject referenced more than once has one canonical path, and the menu keys its items by path.
                    // A child without a path is not listed but still counts for the sidebar flag of its parent.
                    var path = _pathResolver.GetPath(child, PathStyle.Canonical);
                    var isListed = path is not null && _listedPaths.Add(path);
                    AddChild(new NavigationStructureChild(
                        GetOrAddNode(state), childInfo.Index?.ToString() ?? property.Name, path, isListed));
                }
            }
        }

        _listedPaths.Clear();
        _nodes[node] = _nodes[node] with { ChildrenStart = start, ChildrenCount = _childCount - start };
    }

    private void AddChild(NavigationStructureChild child)
    {
        if (_childCount == _children.Length)
        {
            Array.Resize(ref _children, _children.Length * 2);
        }

        _children[_childCount++] = child;
    }

    private int GetOrAddNode(int stateIndex)
    {
        ref var state = ref _states[stateIndex];
        if (state.Node > 0)
        {
            return state.Node - 1;
        }

        if (_nodeCount == _nodes.Length)
        {
            Array.Resize(ref _nodes, _nodes.Length * 2);
        }

        var node = _nodeCount++;
        _nodes[node] = new NavigationStructureNode(state.Subject, state.IsPage, state.HasPages, 0, 0);
        state.Node = node + 1;
        return node;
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

    private struct SubjectState
    {
        public IInterceptorSubject Subject;
        public bool IsBrowsable;
        public bool IsPage;
        public bool HasPages;

        // The order in which the walk reached the subject, 0 before, and its component bookkeeping.
        public int WalkOrder;
        public int LowLink;
        public bool IsOnStack;

        // The index of the subject's node plus one, 0 while it has none.
        public int Node;
    }

    private struct WalkFrame
    {
        public int State;
        public int Start;
        public int End;
        public int Next;
    }

    private readonly record struct TypeFlags(bool IsBrowsable, bool IsPage);
}
