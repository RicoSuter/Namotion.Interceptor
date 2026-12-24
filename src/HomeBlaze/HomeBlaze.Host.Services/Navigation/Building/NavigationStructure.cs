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

    // Whether a page is below each state, by the same index.
    private readonly NavigationReachability _reachability = new();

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

    /// <summary>
    /// Walks the graph below <paramref name="root"/>. The structure is current afterwards when
    /// <paramref name="structureVersion"/> is even, the version read before the walk.
    /// </summary>
    public void Build(IInterceptorSubject root, long pathsVersion, long structureVersion)
    {
        // Not current until the walk completes: a walk that throws leaves part of the nodes overwritten, which must not
        // match the same versions again.
        _root = null;
        Array.Clear(_nodes, 0, _nodeCount);
        _nodeCount = 0;
        Array.Clear(_children, 0, _childCount);
        _childCount = 0;

        try
        {
            var rootState = AddState(root, GetTypeFlags(root.GetType()));
            var edges = new WalkEdges(this);
            _reachability.HasPagesBelow(rootState, ref edges);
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
        _reachability.Reset();
        _listedPaths.Clear();
    }

    private void AddWalkChildren(IInterceptorSubject subject, List<int> children)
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
                    children.Add(index);
                }
            }
        }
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
                        !(childState.IsPage || _reachability.HasPages(state)))
                    {
                        continue;
                    }

                    // A subject referenced more than once has one canonical path, and the menu keys its items by path.
                    // A child reached from the root has a path unless the graph changed during the walk; one without a
                    // path is not listed but still counts for the sidebar flag of its parent.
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
        _nodes[node] = new NavigationStructureNode(state.Subject, state.IsPage, _reachability.HasPages(stateIndex), 0, 0);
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

        // The index of the subject's node plus one, 0 while it has none.
        public int Node;
    }

    // The walk follows every browsable child and adds a state for each one it reaches first.
    private readonly struct WalkEdges : INavigationReachabilityEdges
    {
        private readonly NavigationStructure _structure;

        public WalkEdges(NavigationStructure structure)
        {
            _structure = structure;
        }

        public void AddChildren(int node, List<int> children)
            => _structure.AddWalkChildren(_structure._states[node].Subject, children);

        public bool IsPage(int node) => _structure._states[node].IsPage;
    }

    private readonly record struct TypeFlags(bool IsBrowsable, bool IsPage);
}
