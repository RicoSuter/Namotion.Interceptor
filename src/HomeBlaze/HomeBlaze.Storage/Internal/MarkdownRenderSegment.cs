using System.Collections.Immutable;
using System.Text;
using System.Web;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components.Abstractions.TimeZones;
using HomeBlaze.Storage.Internal.Templates;
using Namotion.Interceptor;

namespace HomeBlaze.Storage.Internal;

/// <summary>One block of markup or one widget of a page or of a fragment.</summary>
/// <param name="Html">The markup of a block without expressions, or null.</param>
/// <param name="Widget">The widget, or null for a block.</param>
/// <param name="Start">
/// The segment that starts the markup as a text block or as other content, when the text is grouped, or null.
/// </param>
/// <param name="Parts">The HTML and the expressions of a block with expressions, or default.</param>
/// <param name="Frames">
/// The steps that render a block with expressions element by element, or default when it must be rendered as one markup string.
/// </param>
public readonly record struct MarkdownRenderSegment(
    string? Html,
    IInterceptorSubject? Widget,
    HtmlSegment? Start = null,
    ImmutableArray<MarkupTemplatePart> Parts = default,
    ImmutableArray<MarkupTemplateFrame> Frames = default)
{
    /// <summary>
    /// Gets the markup of the block with the current values, or null for a widget. Call it during the render, which records
    /// the values it reads.
    /// </summary>
    /// <param name="timeZone">The time zone of the viewer for dates, or null for the time zone of the server.</param>
    /// <param name="permissions">The permissions of the viewer the values are shown to.</param>
    /// <param name="values">The values that the render has read so far, or null to read every value again.</param>
    public string? GetMarkup(ITimeZoneDisplay? timeZone, IUserPermissions permissions, MarkdownPathValues? values = null)
    {
        if (Parts.IsDefault)
        {
            return Html;
        }

        var markup = new StringBuilder();
        foreach (var part in Parts)
        {
            if (part.Expression is null)
            {
                markup.Append(part.Text);
            }
            else if (part.Expression.Error is { } error)
            {
                markup.Append("<span class=\"mud-error-text\" data-testid=\"expression-error\">");
                markup.Append(HttpUtility.HtmlEncode(error));
                markup.Append("</span>");
            }
            else
            {
                markup.Append(HttpUtility.HtmlEncode(part.GetText(timeZone, permissions, values)));
            }
        }

        return markup.ToString();
    }
}
