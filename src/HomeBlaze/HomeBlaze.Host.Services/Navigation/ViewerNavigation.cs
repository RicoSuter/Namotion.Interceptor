using System.Runtime.CompilerServices;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Host.Services.Navigation.Building;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor;

namespace HomeBlaze.Host.Services.Navigation;

/// <summary>
/// The navigation as one viewer may see it, and the only way for a component to get a navigation tree: the shared tree
/// of <see cref="NavigationTreeService"/>, which is built for no viewer, without the entries that
/// <see cref="IUserPermissions.CanRead(Namotion.Interceptor.Registry.Abstractions.RegisteredSubject)"/> does not allow.
/// Scoped as the permissions are, per circuit and per request.
/// </summary>
/// <remarks>
/// A component that shows the tree reads it in its render and renders again on <see cref="IUserPermissions.Changed"/>, as
/// <c>PermissionsComponentBase</c> does. Changes of the graph render it again through component tracking.
/// </remarks>
public sealed class ViewerNavigation
{
    private readonly NavigationTreeService _treeService;
    private readonly IUserPermissions _permissions;
    private readonly ILogger<ViewerNavigation> _logger;

    // Only the source of instances that show the same, never an answer: every call decides about every entry again.
    private volatile NavigationTree _previous = NavigationTree.Empty;

    // The subjects whose check threw and was logged, without keeping them alive. Every render asks again.
    private readonly ConditionalWeakTable<IInterceptorSubject, object> _failedSubjects = [];

    /// <summary>
    /// Initializes a new instance of the <see cref="ViewerNavigation"/> class.
    /// </summary>
    public ViewerNavigation(NavigationTreeService treeService, IUserPermissions permissions, ILogger<ViewerNavigation> logger)
    {
        ArgumentNullException.ThrowIfNull(treeService);
        ArgumentNullException.ThrowIfNull(permissions);
        ArgumentNullException.ThrowIfNull(logger);

        _treeService = treeService;
        _permissions = permissions;
        _logger = logger;
    }

    /// <summary>
    /// Gets the navigation of <paramref name="root"/> with the entries the viewer may see at this moment: a subject the
    /// viewer may not read is left out with what is below it, and so is one that is no page and leads to none the viewer
    /// is shown. Whether an entry has pages below it is told from what the viewer is shown. Returns the tree of the last
    /// call while it shows the same, and otherwise keeps each node that shows the same.
    /// </summary>
    /// <exception cref="InvalidOperationException"><paramref name="root"/> is not the root the navigation follows.</exception>
    public NavigationTree GetTree(IInterceptorSubject root)
    {
        // What the permissions answer depends on the structure of the graph as well, so a render that calls this renders
        // again after every build, also after one that changes nothing in the shared tree.
        _treeService.TrackBuilds();
        var tree = NavigationTreeFilter.Filter(_treeService.GetTree(root), _previous, _permissions, OnCheckFailed);
        _previous = tree;
        return tree;
    }

    private void OnCheckFailed(IInterceptorSubject subject, Exception exception)
    {
        if (_failedSubjects.TryAdd(subject, string.Empty))
        {
            _logger.LogWarning(exception,
                "Whether a subject of type {Type} may be shown in the navigation could not be decided, so it is not shown. Logged once for each viewer.",
                subject.GetType().Name);
        }
    }
}
