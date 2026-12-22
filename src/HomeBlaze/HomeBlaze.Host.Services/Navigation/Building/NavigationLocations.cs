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

    // Over the structure, with only the edges to subjects located in the sidebar.
    private readonly NavigationReachability _reachability = new();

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
        _reachability.Reset();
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
    /// through subjects located in the sidebar.
    /// </summary>
    public bool HasNavigationBarPages(int node)
    {
        var edges = new NavigationBarEdges(this);
        return _reachability.HasPagesBelow(node, ref edges);
    }

    private struct NodeState
    {
        public bool IsLocationRead;
        public NavigationLocation Location;
    }

    // The walk follows every child in the structure, listed or not, that is located in the sidebar.
    private readonly struct NavigationBarEdges : INavigationReachabilityEdges
    {
        private readonly NavigationLocations _locations;

        public NavigationBarEdges(NavigationLocations locations)
        {
            _locations = locations;
        }

        public void AddChildren(int node, List<int> children)
        {
            foreach (var child in _locations._structure.GetChildren(node))
            {
                if (_locations.GetLocation(child.Node) == NavigationLocation.NavBar)
                {
                    children.Add(child.Node);
                }
            }
        }

        public bool IsPage(int node) => _locations._structure.GetNode(node).IsPage;
    }
}
