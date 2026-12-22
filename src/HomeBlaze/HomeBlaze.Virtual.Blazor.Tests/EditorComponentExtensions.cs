using Bunit;
using HomeBlaze.Components.Abstractions;
using Microsoft.AspNetCore.Components;

namespace HomeBlaze.Virtual.Blazor.Tests;

/// <summary>The steps of a user in a rendered edit component of a subject type with entries.</summary>
internal static class EditorComponentExtensions
{
    public static Task ShowTabAsync<TComponent>(this IRenderedComponent<TComponent> editor, string tab)
        where TComponent : IComponent, ISubjectEditComponent =>
        editor.Find($"[data-testid=virtual-tab-{tab}]").ClickAsync();

    public static Task SelectEntryAsync<TComponent>(this IRenderedComponent<TComponent> editor, string path)
        where TComponent : IComponent, ISubjectEditComponent =>
        editor.Find($"[data-testid='virtual-entry-{path}'] > .mud-treeview-item-content").ClickAsync();

    /// <summary>Gets the error text under the field with the test id; null when the field shows none.</summary>
    public static string? GetFieldError<TComponent>(this IRenderedComponent<TComponent> editor, string testId)
        where TComponent : IComponent, ISubjectEditComponent =>
        editor.Find($"[data-testid={testId}]").Closest(".mud-input-control")!.QuerySelector(".mud-input-helper-text.mud-input-error")?.TextContent.Trim();

    /// <summary>Gets the count in the badge of the tab and its description for assistive technology; nulls without a badge.</summary>
    public static (string? Count, string? Description) GetTabProblems<TComponent>(this IRenderedComponent<TComponent> editor, string tab)
        where TComponent : IComponent, ISubjectEditComponent
    {
        var header = editor.Find($"[data-testid=virtual-tab-{tab}]");
        return (header.QuerySelector(".mud-badge")?.TextContent.Trim(), header.GetAttribute("aria-description"));
    }

    public static Task SaveAsync<TComponent>(this IRenderedComponent<TComponent> editor)
        where TComponent : IComponent, ISubjectEditComponent =>
        editor.InvokeAsync(() => editor.Instance.SaveAsync(CancellationToken.None));
}
