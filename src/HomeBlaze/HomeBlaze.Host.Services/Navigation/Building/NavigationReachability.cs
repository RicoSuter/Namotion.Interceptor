using System.Runtime.InteropServices;

namespace HomeBlaze.Host.Services.Navigation.Building;

/// <summary>
/// Whether a page is below a node, over the edges an <see cref="INavigationReachabilityEdges"/> lists. Computed with
/// Tarjan's strongly connected components in a walk without recursion, so it is exact in cycles: every node of a
/// component reaches the same nodes. Nodes are added as the walk reaches them.
/// </summary>
/// <remarks>Not thread-safe: one walk at a time.</remarks>
internal sealed class NavigationReachability
{
    private NodeState[] _states = new NodeState[64];

    // One more than the highest node a walk reached since the last reset.
    private int _stateCount;

    // The frames of the walk, the children each frame visits, in segments in the order of the frames, and the nodes of
    // the components that are not complete yet.
    private WalkFrame[] _walkFrames = new WalkFrame[64];
    private int _walkFrameCount;
    private readonly List<int> _walkChildren = [];
    private readonly List<int> _componentStack = [];
    private int _walkOrder;

    /// <summary>Forgets every node, also after a walk that threw.</summary>
    public void Reset()
    {
        Array.Clear(_states, 0, _stateCount);
        _stateCount = 0;
        _walkFrameCount = 0;
        _walkChildren.Clear();
        _componentStack.Clear();
        _walkOrder = 0;
    }

    /// <summary>
    /// Whether a page is below the node at <paramref name="node"/>, walking it and every node below it that no walk since
    /// the last reset reached.
    /// </summary>
    public bool HasPagesBelow<TEdges>(int node, ref TEdges edges)
        where TEdges : struct, INavigationReachabilityEdges
    {
        if (node >= _stateCount || _states[node].WalkOrder == 0)
        {
            Walk(node, ref edges);
        }

        return _states[node].HasPages;
    }

    /// <summary>Whether a page is below the node at <paramref name="node"/>, which a walk since the last reset reached.</summary>
    public bool HasPages(int node) => _states[node].HasPages;

    private void Walk<TEdges>(int start, ref TEdges edges)
        where TEdges : struct, INavigationReachabilityEdges
    {
        Visit(start, ref edges);
        while (_walkFrameCount > 0)
        {
            ref var frame = ref _walkFrames[_walkFrameCount - 1];
            var parent = frame.Node;
            if (frame.Next < frame.End)
            {
                var child = _walkChildren[frame.Next];
                if (child >= _stateCount || _states[child].WalkOrder == 0)
                {
                    // Visit may grow _walkFrames and _states, so frame is not used again in this iteration.
                    Visit(child, ref edges);
                    continue;
                }

                frame.Next++;
                ref var parentState = ref _states[parent];
                ref var childState = ref _states[child];
                if (childState.IsOnStack)
                {
                    parentState.LowLink = Math.Min(parentState.LowLink, childState.LowLink);
                }

                parentState.HasPages |= edges.IsPage(child) || childState.HasPages;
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

    private void Visit<TEdges>(int node, ref TEdges edges)
        where TEdges : struct, INavigationReachabilityEdges
    {
        if (node >= _stateCount)
        {
            if (node >= _states.Length)
            {
                Array.Resize(ref _states, Math.Max(node + 1, _states.Length * 2));
            }

            _stateCount = node + 1;
        }

        var order = ++_walkOrder;
        ref var state = ref _states[node];
        state.WalkOrder = order;
        state.LowLink = order;
        state.IsOnStack = true;
        _componentStack.Add(node);

        var start = _walkChildren.Count;
        edges.AddChildren(node, _walkChildren);

        if (_walkFrameCount == _walkFrames.Length)
        {
            Array.Resize(ref _walkFrames, _walkFrames.Length * 2);
        }

        _walkFrames[_walkFrameCount++] = new WalkFrame { Node = node, Start = start, End = _walkChildren.Count, Next = start };
    }

    private void CompleteComponent(int rootNode)
    {
        var stack = CollectionsMarshal.AsSpan(_componentStack);
        var start = stack.LastIndexOf(rootNode);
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

    private struct NodeState
    {
        // The order in which the walk reached the node, 0 before, and its component bookkeeping.
        public int WalkOrder;
        public int LowLink;
        public bool IsOnStack;
        public bool HasPages;
    }

    private struct WalkFrame
    {
        public int Node;
        public int Start;
        public int End;
        public int Next;
    }
}
