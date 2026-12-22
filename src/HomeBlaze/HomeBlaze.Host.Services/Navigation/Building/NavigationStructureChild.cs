namespace HomeBlaze.Host.Services.Navigation.Building;

/// <summary>
/// A child of a node of a <see cref="NavigationStructure"/> that is a page or has a page below it, in the order of the
/// parent's properties. A subject held by several properties of the parent is a child once per property; one held more
/// than once by a collection or dictionary property is a child once for it, with its first key or position.
/// </summary>
/// <param name="Node">The index of the child's node.</param>
/// <param name="Key">The key or index of the child in the property, or the property's name.</param>
/// <param name="Path">The canonical path of the child, or null when it has none.</param>
/// <param name="IsListed">
/// Whether the child becomes an entry of its parent: it has a path, and no earlier child of the parent has the same.
/// </param>
internal readonly record struct NavigationStructureChild(int Node, string Key, string? Path, bool IsListed);
