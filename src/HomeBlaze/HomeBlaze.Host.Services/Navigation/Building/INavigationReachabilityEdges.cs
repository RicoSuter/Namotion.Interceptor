namespace HomeBlaze.Host.Services.Navigation.Building;

/// <summary>The edges a <see cref="NavigationReachability"/> walk follows, between nodes numbered from 0.</summary>
internal interface INavigationReachabilityEdges
{
    /// <summary>Adds the nodes the walk follows from <paramref name="node"/> to <paramref name="children"/>.</summary>
    void AddChildren(int node, List<int> children);

    /// <summary>Whether the node at <paramref name="node"/> is a page.</summary>
    bool IsPage(int node);
}
