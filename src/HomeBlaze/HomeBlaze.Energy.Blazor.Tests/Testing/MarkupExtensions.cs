using System.Text.RegularExpressions;
using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;

namespace HomeBlaze.Energy.Blazor.Tests.Testing;

/// <summary>Finds elements of a page by their test id, and their text as a reader sees it.</summary>
internal static partial class MarkupExtensions
{
    public static IReadOnlyList<IElement> FindAllById<T>(this IRenderedComponent<T> component, string testId)
        where T : IComponent =>
        [.. component.FindAll($"[data-testid={testId}]")];

    public static string Text<T>(this IRenderedComponent<T> component, string testId)
        where T : IComponent =>
        component.Find($"[data-testid={testId}]").Text();

    /// <summary>The texts of all elements with a space between them, because the layout separates them.</summary>
    public static string Text(this IElement element) =>
        WhiteSpace().Replace(string.Join(' ', element.GetDescendants().OfType<IText>().Select(text => text.Data)), " ").Trim();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhiteSpace();
}
