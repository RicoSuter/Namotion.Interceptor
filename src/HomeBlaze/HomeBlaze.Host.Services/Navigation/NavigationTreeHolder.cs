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

    public NavigationTreeHolder()
    {
        Tree = NavigationTree.Empty;
    }
}
