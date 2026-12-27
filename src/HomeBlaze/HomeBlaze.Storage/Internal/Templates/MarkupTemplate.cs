using System.Collections.Immutable;
using HomeBlaze.Components.Abstractions.TimeZones;

namespace HomeBlaze.Storage.Internal.Templates;

/// <summary>
/// A block of a page with the values of expressions, as the steps that render it element by element. The steps are the same
/// for every render, so that a changed value changes only the text or the attribute that shows it.
/// </summary>
/// <param name="frames">The steps in order.</param>
/// <param name="expressions">The expressions of the block in order.</param>
public sealed class MarkupTemplate(ImmutableArray<MarkupTemplateFrame> frames, ImmutableArray<RenderExpression> expressions)
{
    /// <summary>The steps in order.</summary>
    public ImmutableArray<MarkupTemplateFrame> Frames { get; } = frames;

    /// <summary>
    /// Gets the text of a <see cref="MarkupTemplateFrameKind.Value"/> or the value of a
    /// <see cref="MarkupTemplateFrameKind.Attribute"/>. Call it during the render, which records the values it reads.
    /// </summary>
    /// <param name="frame">One of the <see cref="Frames"/>.</param>
    /// <param name="timeZone">The time zone of the viewer for dates, or null for the time zone of the server.</param>
    public string GetText(in MarkupTemplateFrame frame, ITimeZoneDisplay? timeZone)
    {
        if (frame.Kind == MarkupTemplateFrameKind.Value)
        {
            return expressions[frame.ValueIndex].GetText(timeZone);
        }

        var parts = frame.Parts;
        if (parts.Length < 2)
        {
            return parts.IsEmpty ? string.Empty : GetText(parts[0], timeZone);
        }

        var texts = new string[parts.Length];
        for (var index = 0; index < texts.Length; index++)
        {
            texts[index] = GetText(parts[index], timeZone);
        }

        return string.Concat(texts);
    }

    private string GetText(MarkupTemplatePart part, ITimeZoneDisplay? timeZone) =>
        part.Text ?? expressions[part.ValueIndex].GetText(timeZone);
}
