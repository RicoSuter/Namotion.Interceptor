using System.ComponentModel;
using HomeBlaze.Abstractions;
using HomeBlaze.Components.Abstractions.TimeZones;
using HomeBlaze.Services;
using HomeBlaze.Authorization.Abstractions;
using Namotion.Interceptor.Expressions;
using HomeBlaze.Storage.Files;
using HomeBlaze.Storage.Pages;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Storage.Internal;

/// <summary>
/// Shows the value of an expression in the text of a page. A path with a / prefix resolves from the root. Every other path
/// resolves from the page, and its first segment can be the name of a block on that page.
/// </summary>
[InterceptorSubject]
[Browsable(false)]
public partial class RenderExpression : ITitleProvider
{
    private readonly SubjectPathResolver _pathResolver;
    private readonly ParsedExpression? _expression;

    /// <summary>The text between the braces, as the page has it.</summary>
    public string Text { get; }

    /// <summary>What is wrong with the expression as written, or null. It is shown in place of the value.</summary>
    public string? Error { get; }

    public MarkdownFile Parent { get; }

    public string? Title => null;

    public RenderExpression(string text, MarkdownFile parent, SubjectPathResolver pathResolver)
    {
        Text = text;
        Parent = parent;
        _pathResolver = pathResolver;
        _expression = MarkdownExpressions.Parse(text, out var error);
        Error = error;
    }

    /// <summary>
    /// Gets the value as the page shows it to a viewer. A property that the viewer may not read is missing like one that
    /// does not exist, also in the cases of a value map, so that a hidden value cannot be told from a wrong path. A missing
    /// value gives an empty text. Call it during a render, so that what it reads is recorded and a change of it renders again.
    /// </summary>
    /// <param name="timeZone">The time zone of the viewer for dates, or null for the time zone of the server.</param>
    /// <param name="permissions">The permissions of the viewer the text is shown to.</param>
    /// <param name="values">The values that the render has read so far, or null to read every value again.</param>
    public string GetText(ITimeZoneDisplay? timeZone, IUserPermissions permissions, MarkdownPathValues? values = null)
    {
        if (_expression is null)
        {
            return string.Empty;
        }

        var context = new MarkdownExpressionContext(_pathResolver, Parent, timeZone, permissions, values);
        return context.ToText(_expression.Evaluate(ref context));
    }
}
