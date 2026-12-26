using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Host.Services.Navigation;

/// <summary>
/// Holds the published navigation tree, so that a component that reads it in its render renders again when a new tree
/// is published. Created in a context of its own, so that observers of the graph's changes do not see it.
/// </summary>
[InterceptorSubject]
internal partial class NavigationTreeHolder
{
    public partial NavigationTree Tree { get; set; }

    /// <summary>
    /// The number of the last build that published no tree, also of one that threw, so that a component that filters the
    /// tree for a viewer renders again after it as well.
    /// </summary>
    public partial int UnpublishedBuildNumber { get; set; }

    public NavigationTreeHolder()
    {
        Tree = NavigationTree.Empty;
    }
}
