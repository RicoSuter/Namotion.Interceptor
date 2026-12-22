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

    public static Task SaveAsync<TComponent>(this IRenderedComponent<TComponent> editor)
        where TComponent : IComponent, ISubjectEditComponent =>
        editor.InvokeAsync(() => editor.Instance.SaveAsync(CancellationToken.None));
}
