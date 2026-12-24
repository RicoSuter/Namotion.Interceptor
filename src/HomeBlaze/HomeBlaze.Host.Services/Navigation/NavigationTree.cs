using System.Collections.Immutable;
using HomeBlaze.Components.Abstractions.Pages;
using Namotion.Interceptor;

namespace HomeBlaze.Host.Services.Navigation;

/// <summary>
/// The navigation of a root: the sidebar tree and the top bar items. Immutable and compared by reference only, so that
/// every new instance is a change.
/// </summary>
public sealed class NavigationTree
{
    /// <summary>
    /// Gets the tree without a root.
    /// </summary>
    public static NavigationTree Empty { get; } = new(null, ImmutableArray<NavigationNode>.Empty, ImmutableArray<NavigationItem>.Empty);

    internal NavigationTree(
        IInterceptorSubject? root, ImmutableArray<NavigationNode> items, ImmutableArray<NavigationItem> appBarItems)
    {
        Root = root;
        Items = items;
        AppBarItems = appBarItems;
    }

    /// <summary>
    /// Gets the root the tree was built for.
    /// </summary>
    public IInterceptorSubject? Root { get; }

    /// <summary>
    /// Gets the nodes of the root's children, in navigation order: the browsable children that are pages or have a page
    /// below them, ordered by <c>ChildOrdering</c> with the parent's child order, a subject reached through several
    /// properties listed once.
    /// </summary>
    public ImmutableArray<NavigationNode> Items { get; }

    /// <summary>
    /// Gets the pages located in the top bar (<see cref="NavigationLocation.AppBar"/>), depth first in navigation order,
    /// a subject reached more than once listed at its first place.
    /// </summary>
    public ImmutableArray<NavigationItem> AppBarItems { get; }
}
