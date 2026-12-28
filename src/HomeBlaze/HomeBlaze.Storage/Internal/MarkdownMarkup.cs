using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HomeBlaze.Storage.Internal.Templates;
using Namotion.Interceptor;

namespace HomeBlaze.Storage.Internal;

/// <summary>Joins the children of a page or of a fragment into the blocks and widgets that render them.</summary>
public static class MarkdownMarkup
{
    // The blocks of a page are the same for every view of it. A load replaces the children, and an entry goes with its children.
    private static readonly ConditionalWeakTable<IDictionary<string, IInterceptorSubject>, MarkdownRenderSegment[]> SharedSegments = [];

    /// <summary>
    /// Gets the blocks and widgets of the children of a page or of a fragment, in order. The HTML and the expressions between
    /// two widgets are joined, except that a complete top-level block is a segment of its own. The result has no values, so
    /// it stays valid while the children do, and all views of the same children share it unless the text is grouped.
    /// </summary>
    /// <param name="children">The children of the page or of the fragment, which must not change after the call.</param>
    /// <param name="groupsText">
    /// Whether each segment that starts a text block or other content (see <see cref="HtmlSegment.Start"/>) starts markup of
    /// its own, which carries that segment and holds the HTML and the values up to the next one or the next widget. The
    /// markup of a segment that starts a block is there even when it is empty. Text that is grouped has no frames.
    /// </param>
    public static ImmutableArray<MarkdownRenderSegment> GetRenderSegments(IDictionary<string, IInterceptorSubject> children, bool groupsText = false) =>
        ImmutableCollectionsMarshal.AsImmutableArray(groupsText
            ? CreateRenderSegments(children.Values, groupsText: true)
            : SharedSegments.GetValue(children, static children => CreateRenderSegments(children.Values, groupsText: false)));

    private static MarkdownRenderSegment[] CreateRenderSegments(ICollection<IInterceptorSubject> children, bool groupsText)
    {
        var result = new List<MarkdownRenderSegment>();
        var block = new BlockParts(result, groupsText);
        HtmlSegment? start = null;

        foreach (var child in children)
        {
            if (child is HtmlSegment html)
            {
                if (!groupsText)
                {
                    AppendHtml(html, block, result);
                    continue;
                }

                if (html.Start != HtmlSegmentStart.None)
                {
                    block.Flush(start);
                    start = html;
                }

                block.Add(html.Html);
            }
            else if (child is RenderExpression expression)
            {
                block.Add(expression);
            }
            else
            {
                // HTML and expressions are joined, so that an expression can sit inside an HTML attribute.
                block.Flush(start);
                start = null;
                result.Add(new MarkdownRenderSegment(null, child));
            }
        }

        block.Flush(start);
        return [.. result];
    }

    // Each top-level block is a segment of its own, so a value change replaces only the block that shows it. Only
    // the parts at both ends can join an expression, so the parts between are added as they are, and so is a block that
    // the segments before started without an expression in it.
    private static void AppendHtml(HtmlSegment html, BlockParts block, List<MarkdownRenderSegment> result)
    {
        var blocks = html.Blocks;
        for (var index = 0; index < blocks.Length; index++)
        {
            var joinsBefore = index == 0 && !html.StartsWithBlock;
            var joinsAfter = index == blocks.Length - 1 && !html.EndsWithBlock;
            if (!joinsBefore)
            {
                block.Flush();
            }

            if (joinsBefore && !joinsAfter && html.JoinedBlock is not null)
            {
                block.Clear();
                result.Add(new MarkdownRenderSegment(html.JoinedBlock, null));
            }
            else if (joinsBefore || joinsAfter)
            {
                block.Add(blocks[index]);
            }
            else
            {
                result.Add(new MarkdownRenderSegment(blocks[index], null));
            }
        }

        if (html.EndsWithBlock)
        {
            block.Flush();
        }
    }

    /// <summary>Collects the HTML and the expressions of a block, and adds the block to the segments.</summary>
    private sealed class BlockParts(List<MarkdownRenderSegment> result, bool groupsText)
    {
        private readonly List<MarkupTemplatePart> _parts = [];

        public void Add(string html) => _parts.Add(new MarkupTemplatePart(html));

        public void Add(RenderExpression expression) => _parts.Add(new MarkupTemplatePart(null, expression));

        public void Clear() => _parts.Clear();

        public void Flush(HtmlSegment? start = null)
        {
            if (_parts.Exists(static part => part.Expression is not null))
            {
                result.Add(new MarkdownRenderSegment(null, null, start, [.. _parts], groupsText ? default : ReadFrames()));
            }
            else if (string.Concat(_parts.Select(static part => part.Text)) is var html && (html.Length > 0 || start is not null))
            {
                result.Add(new MarkdownRenderSegment(html, null, start));
            }

            Clear();
        }

        private ImmutableArray<MarkupTemplateFrame> ReadFrames()
        {
            // The message of an error is markup with an element, which can stand where only a value can.
            if (_parts.Exists(static part => part.Expression?.Error is not null || part.Text?.Contains(MarkupTemplateReader.ValuePlaceholder) == true))
            {
                return default;
            }

            var markup = string.Concat(_parts.Select(static part => part.Text ?? $"{MarkupTemplateReader.ValuePlaceholder}"));
            return MarkupTemplateReader.Read(markup, [.. _parts.Select(static part => part.Expression).OfType<RenderExpression>()]);
        }
    }
}
