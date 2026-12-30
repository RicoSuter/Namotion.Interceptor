using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry.Attributes;

namespace HomeBlaze.Storage.Pages;

/// <summary>
/// The content of one open slot: HTML, expressions and widgets in page order.
/// </summary>
[InterceptorSubject]
public partial class MarkdownFragment
{
    public MarkdownFragment()
    {
        Children = MarkdownContent.Empty;
    }

    /// <summary>
    /// The content, with the widgets keyed like the children of a page.
    /// </summary>
    [InlinePaths]
    public partial MarkdownContent Children { get; internal set; }
}
