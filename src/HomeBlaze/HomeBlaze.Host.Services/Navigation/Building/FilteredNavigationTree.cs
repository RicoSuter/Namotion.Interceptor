using System.Collections.Immutable;
using Namotion.Interceptor;

namespace HomeBlaze.Host.Services.Navigation.Building;

/// <summary>
/// What one viewer was shown last: <paramref name="Tree"/>, filtered from <paramref name="SharedTree"/> with
/// <paramref name="Answers"/>, whether the viewer could read each subject of the shared tree. The answers are only compared
/// with new ones and never decide what is shown.
/// </summary>
internal sealed record FilteredNavigationTree(
    NavigationTree SharedTree, NavigationTree Tree, ImmutableArray<(IInterceptorSubject Subject, bool IsReadable)> Answers)
{
    /// <summary>Gets the tree of a viewer who was shown nothing yet.</summary>
    public static FilteredNavigationTree Empty { get; } = new(NavigationTree.Empty, NavigationTree.Empty, []);
}
