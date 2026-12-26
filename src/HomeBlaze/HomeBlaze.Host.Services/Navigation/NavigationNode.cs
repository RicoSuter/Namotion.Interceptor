using System.Collections.Immutable;

namespace HomeBlaze.Host.Services.Navigation;

/// <summary>
/// An entry of the navigation tree with the entries below it. Immutable; a node that shows the same as in the previous
/// tree is the same instance.
/// </summary>
public sealed class NavigationNode
{
    internal NavigationNode(NavigationItem item, ImmutableArray<NavigationNode> children)
    {
        Item = item;
        Children = children;
    }

    /// <summary>
    /// Gets the item of the node.
    /// </summary>
    public NavigationItem Item { get; }

    /// <summary>
    /// Gets the nodes below the item when it is a folder, in navigation order. Empty for a folder whose own entry is still
    /// being built when the walk reaches it again, as in a cycle; otherwise a subject has the same children wherever it
    /// appears.
    /// </summary>
    public ImmutableArray<NavigationNode> Children { get; }
}
