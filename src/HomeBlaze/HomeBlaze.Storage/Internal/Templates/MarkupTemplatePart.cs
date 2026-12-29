using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components.Abstractions.TimeZones;

namespace HomeBlaze.Storage.Internal.Templates;

/// <summary>One part of a block or of the value of an attribute: a text that never changes, or an expression.</summary>
/// <param name="Text">The text, or null for an expression.</param>
/// <param name="Expression">The expression, or null for a text.</param>
public readonly record struct MarkupTemplatePart(string? Text, RenderExpression? Expression = null)
{
    /// <summary>Gets the text or the current value. Call it during the render, which records the values it reads.</summary>
    /// <param name="timeZone">The time zone of the viewer for dates, or null for the time zone of the server.</param>
    /// <param name="permissions">The permissions of the viewer the values are shown to.</param>
    /// <param name="values">The values that the render has read so far, or null to read every value again.</param>
    public string GetText(ITimeZoneDisplay? timeZone, IUserPermissions permissions, MarkdownPathValues? values = null) =>
        Expression is null ? Text ?? string.Empty : Expression.GetText(timeZone, permissions, values);
}
