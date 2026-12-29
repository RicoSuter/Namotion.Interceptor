using System.Collections.Immutable;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components.Abstractions.TimeZones;

namespace HomeBlaze.Storage.Internal.Templates;

/// <summary>
/// One step of rendering a block with values. The steps of a block are the same for every render, so that a changed value
/// changes only the text or the attribute that shows it.
/// </summary>
/// <param name="Kind">What the frame renders.</param>
/// <param name="Name">The markup, the name of the element or the name of the attribute, or null.</param>
/// <param name="Parts">The parts of the value of an attribute, or the expression of a value.</param>
/// <param name="Key">
/// Identifies an element at the top of the block by its own markup and expressions, or null. After a reload, only an element
/// with the same ones keeps what the browser holds for it, such as whether it is open.
/// </param>
public readonly record struct MarkupTemplateFrame(
    MarkupTemplateFrameKind Kind, string? Name = null, ImmutableArray<MarkupTemplatePart> Parts = default, object? Key = null)
{
    /// <summary>
    /// Gets the text of a <see cref="MarkupTemplateFrameKind.Value"/> or of a <see cref="MarkupTemplateFrameKind.Attribute"/>.
    /// Call it during the render, which records the values it reads.
    /// </summary>
    /// <param name="timeZone">The time zone of the viewer for dates, or null for the time zone of the server.</param>
    /// <param name="permissions">The permissions of the viewer the values are shown to.</param>
    /// <param name="values">The values that the render has read so far, or null to read every value again.</param>
    public string GetText(ITimeZoneDisplay? timeZone, IUserPermissions permissions, MarkdownPathValues? values = null)
    {
        if (Parts.Length < 2)
        {
            return Parts.IsEmpty ? string.Empty : Parts[0].GetText(timeZone, permissions, values);
        }

        var texts = new string[Parts.Length];
        for (var index = 0; index < texts.Length; index++)
        {
            texts[index] = Parts[index].GetText(timeZone, permissions, values);
        }

        return string.Concat(texts);
    }
}
