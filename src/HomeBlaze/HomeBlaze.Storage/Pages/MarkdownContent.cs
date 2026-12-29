using System.Collections.Immutable;
using System.Collections.ObjectModel;
using HomeBlaze.Storage.Internal;
using Namotion.Interceptor;

namespace HomeBlaze.Storage.Pages;

/// <summary>
/// The content of a page or of a slot. The entries are the widgets by their key, which are the children in the object graph.
/// <see cref="Items"/> also has the text and the expressions, which are not in the graph.
/// </summary>
public sealed class MarkdownContent : ReadOnlyDictionary<string, IInterceptorSubject>
{
    internal MarkdownContent(IDictionary<string, IInterceptorSubject> widgets, ImmutableArray<object> items) : base(widgets)
    {
        Items = items;
    }

    /// <summary>Gets content without anything in it.</summary>
    public static new MarkdownContent Empty { get; } = new(new Dictionary<string, IInterceptorSubject>(), []);

    /// <summary>Gets each <see cref="HtmlSegment"/>, <see cref="RenderExpression"/> and widget in page order.</summary>
    public ImmutableArray<object> Items { get; }

    /// <summary>The segments that all views of the content share, see <see cref="MarkdownMarkup.GetRenderSegments"/>.</summary>
    internal MarkdownRenderSegment[]? RenderSegments { get; set; }
}
