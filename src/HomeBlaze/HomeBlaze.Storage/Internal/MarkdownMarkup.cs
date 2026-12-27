using System.Collections.Immutable;
using System.Text;
using System.Web;
using HomeBlaze.Components.Abstractions.TimeZones;
using HomeBlaze.Storage.Internal.Templates;
using Namotion.Interceptor;

namespace HomeBlaze.Storage.Internal;

/// <summary>One markup string, one template or one widget of a page or of a fragment.</summary>
/// <param name="Html">The markup, or null for a template or a widget.</param>
/// <param name="Widget">The widget, or null for markup or a template.</param>
/// <param name="Start">
/// The segment that starts the markup as a text block or as other content, when the text is grouped, or null.
/// </param>
/// <param name="Template">The template of a block with values, or null for markup or a widget.</param>
public readonly record struct MarkdownRenderSegment(
    string? Html, IInterceptorSubject? Widget, HtmlSegment? Start = null, MarkupTemplate? Template = null);

/// <summary>Joins the children of a page or of a fragment into the markup strings and widgets that render them.</summary>
public static class MarkdownMarkup
{
    /// <summary>
    /// Gets the markup strings and widgets of the children of a page or of a fragment, in order. The HTML and the
    /// values of expressions between two widgets are joined, except that a complete top-level block is markup of its own,
    /// which is the same string on every call while its segment is kept.
    /// </summary>
    /// <param name="children">The children of the page or of the fragment.</param>
    /// <param name="timeZone">The time zone of the viewer for dates, or null for the time zone of the server.</param>
    /// <param name="groupsText">
    /// Whether each segment that starts a text block or other content (see <see cref="HtmlSegment.Start"/>) starts markup of
    /// its own, which carries that segment and holds the HTML and the values up to the next one or the next widget. The
    /// markup of a segment that starts a block is there even when it is empty.
    /// </param>
    /// <param name="templates">
    /// The templates of the blocks with values by the first expression of the block, null for a block that has none, which
    /// this method fills. Pass the same dictionary for every render of the same children, or null to get markup only. Text
    /// that is grouped is always markup.
    /// </param>
    public static List<MarkdownRenderSegment> GetRenderSegments(
        IEnumerable<IInterceptorSubject> children,
        ITimeZoneDisplay? timeZone,
        bool groupsText = false,
        Dictionary<RenderExpression, MarkupTemplate?>? templates = null)
    {
        var result = new List<MarkdownRenderSegment>();
        var block = new BlockParts(result, timeZone, groupsText ? null : templates);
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
        return result;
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
    private sealed class BlockParts(
        List<MarkdownRenderSegment> result, ITimeZoneDisplay? timeZone, Dictionary<RenderExpression, MarkupTemplate?>? templates)
    {
        private readonly List<(string? Html, RenderExpression? Expression)> _parts = [];
        private RenderExpression? _firstExpression;

        public void Add(string html) => _parts.Add((html, null));

        public void Add(RenderExpression expression)
        {
            _firstExpression ??= expression;
            _parts.Add((null, expression));
        }

        public void Clear()
        {
            _parts.Clear();
            _firstExpression = null;
        }

        public void Flush(HtmlSegment? start = null)
        {
            if (GetTemplate() is { } template)
            {
                result.Add(new MarkdownRenderSegment(null, null, Template: template));
            }
            else if (JoinMarkup() is { Length: > 0 } markup)
            {
                result.Add(new MarkdownRenderSegment(markup, null, start));
            }
            else if (start is not null)
            {
                result.Add(new MarkdownRenderSegment(string.Empty, null, start));
            }

            Clear();
        }

        private MarkupTemplate? GetTemplate()
        {
            if (templates is null || _firstExpression is null)
            {
                return null;
            }

            if (!templates.TryGetValue(_firstExpression, out var template))
            {
                template = CreateTemplate();
                templates.Add(_firstExpression, template);
            }

            return template;
        }

        private MarkupTemplate? CreateTemplate()
        {
            var markup = new StringBuilder();
            var expressions = ImmutableArray.CreateBuilder<RenderExpression>();
            foreach (var (html, expression) in _parts)
            {
                // The message of an error is markup with an element, which can stand where only a value can.
                if (expression?.Error is not null || html?.Contains(MarkupTemplateReader.ValuePlaceholder) == true)
                {
                    return null;
                }

                if (expression is null)
                {
                    markup.Append(html);
                }
                else
                {
                    markup.Append(MarkupTemplateReader.ValuePlaceholder);
                    expressions.Add(expression);
                }
            }

            var frames = MarkupTemplateReader.Read(markup.ToString());
            return frames.IsDefault ? null : new MarkupTemplate(frames, expressions.ToImmutable());
        }

        private string JoinMarkup()
        {
            if (_parts is [{ Html: { } onlyHtml }])
            {
                return onlyHtml;
            }

            var markup = new StringBuilder();
            foreach (var (html, expression) in _parts)
            {
                if (expression is null)
                {
                    markup.Append(html);
                }
                else if (expression.Error is not null)
                {
                    markup.Append("<span class=\"mud-error-text\" data-testid=\"expression-error\">");
                    markup.Append(HttpUtility.HtmlEncode(expression.Error));
                    markup.Append("</span>");
                }
                else
                {
                    markup.Append(HttpUtility.HtmlEncode(expression.GetText(timeZone)));
                }
            }

            return markup.ToString();
        }
    }
}
