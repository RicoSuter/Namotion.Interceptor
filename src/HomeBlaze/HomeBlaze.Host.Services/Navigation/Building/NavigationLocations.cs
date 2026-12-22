using System.Runtime.InteropServices;
using HomeBlaze.Components.Abstractions.Pages;
using HomeBlaze.Services;

namespace HomeBlaze.Host.Services.Navigation.Building;

/// <summary>
/// The locations of the subjects of a <see cref="NavigationStructure"/> in one build, each read once, and whether a page
/// located in the sidebar is below a subject, reached only through subjects located in the sidebar as well.
/// </summary>
/// <remarks>Not thread-safe: one build at a time.</remarks>
internal sealed class NavigationLocations
{
    private readonly NavigationStructure _structure;
    private readonly NavigationEntryReader _reader;
    private NodeState[] _states = new NodeState[64];
    private int _stateCount;

    // Tarjan's strongly connected components over the structure, with only the edges to subjects located in the sidebar:
    // the frames of the walk and the nodes of the components that are not complete yet.
    private WalkFrame[] _walkFrames = new WalkFrame[16];
    private int _walkFrameCount;
    private readonly List<int> _componentStack = [];
    private int _walkOrder;

    public NavigationLocations(NavigationStructure structure, NavigationEntryReader reader)
    {
        _structure = structure;
        _reader = reader;
    }

    /// <summary>Starts a build over the current nodes of the structure: every location is read again.</summary>
    public void Reset()
    {
        Array.Clear(_states, 0, _stateCount);
        _stateCount = _structure.NodeCount;
        if (_states.Length < _stateCount)
        {
            _states = new NodeState[Math.Max(_stateCount, _states.Length * 2)];
        }

        // Also after a build that threw in the walk.
        _walkFrameCount = 0;
        _componentStack.Clear();
        _walkOrder = 0;
    }

    /// <summary>Gets the location of the subject of the node at <paramref name="node"/>.</summary>
    public NavigationLocation GetLocation(int node)
    {
        ref var state = ref _states[node];
        if (!state.IsLocationRead)
        {
            state.Location = _reader.ReadLocation(_structure.GetNode(node).Subject);
            state.IsLocationRead = true;
        }

        return state.Location;
    }

    /// <summary>
    /// Whether a page located in the sidebar is below the subject of the node at <paramref name="node"/>, reached only
    /// through subjects located in the sidebar. Exact in cycles: every subject of a strongly connected component reaches
    /// the same subjects.
    /// </summary>
    public bool HasNavigationBarPages(int node)
    {
        if (_states[node].WalkOrder == 0)
        {
            Walk(node);
        }

        return _states[node].HasNavigationBarPages;
    }

    private void Walk(int start)
    {
        Visit(start);
        while (_walkFrameCount > 0)
        {
            ref var frame = ref _walkFrames[_walkFrameCount - 1];
            var parent = frame.Node;
            var children = _structure.GetChildren(parent);
            if (frame.Next < children.Length)
            {
                var child = children[frame.Next].Node;
                if (GetLocation(child) != NavigationLocation.NavBar)
                {
                    frame.Next++;
                    continue;
                }

                if (_states[child].WalkOrder == 0)
                {
                    // Visit may grow _walkFrames, so frame is not used again in this iteration.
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

                parentState.HasNavigationBarPages |= _structure.GetNode(child).IsPage || childState.HasNavigationBarPages;
            }
            else
            {
                _walkFrameCount--;
                if (_states[parent].LowLink == _states[parent].WalkOrder)
                {
                    CompleteComponent(parent);
                }
            }
        }
    }

    private void Visit(int node)
    {
        var order = ++_walkOrder;
        ref var state = ref _states[node];
        state.WalkOrder = order;
        state.LowLink = order;
        state.IsOnStack = true;
        _componentStack.Add(node);

        if (_walkFrameCount == _walkFrames.Length)
        {
            Array.Resize(ref _walkFrames, _walkFrames.Length * 2);
        }

        _walkFrames[_walkFrameCount++] = new WalkFrame { Node = node, Next = 0 };
    }

    private void CompleteComponent(int rootNode)
    {
        var stack = CollectionsMarshal.AsSpan(_componentStack);
        var start = stack.LastIndexOf(rootNode);
        var members = stack[start..];

        var hasNavigationBarPages = false;
        foreach (var member in members)
        {
            hasNavigationBarPages |= _states[member].HasNavigationBarPages;
        }

        foreach (var member in members)
        {
            ref var state = ref _states[member];
            state.IsOnStack = false;
            state.HasNavigationBarPages = hasNavigationBarPages;
        }

        CollectionsMarshal.SetCount(_componentStack, start);
    }

    private struct NodeState
    {
        public bool IsLocationRead;
        public NavigationLocation Location;

        // The order in which the walk reached the node, 0 before, and its component bookkeeping.
        public int WalkOrder;
        public int LowLink;
        public bool IsOnStack;
        public bool HasNavigationBarPages;
    }

    private struct WalkFrame
    {
        public int Node;
        public int Next;
    }
}
