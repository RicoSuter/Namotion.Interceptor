using Namotion.Interceptor;

namespace HomeBlaze.Host.Services.Navigation.Building;

/// <summary>
/// A subject of a <see cref="NavigationStructure"/>: the root, or a browsable subject that is a page or has a page below it.
/// </summary>
/// <param name="Subject">The subject.</param>
/// <param name="IsPage">Whether the subject's type has a page component.</param>
/// <param name="HasPages">Whether a browsable page is below the subject, reached through browsable subjects only.</param>
/// <param name="ChildrenStart">The position of the first child of the node in the structure's children.</param>
/// <param name="ChildrenCount">The number of children of the node.</param>
internal readonly record struct NavigationStructureNode(
    IInterceptorSubject Subject, bool IsPage, bool HasPages, int ChildrenStart, int ChildrenCount);
