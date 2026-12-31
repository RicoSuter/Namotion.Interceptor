using System.Diagnostics.CodeAnalysis;
using HomeBlaze.Components.Abstractions;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Components;

internal static class PropertyHistoryViewerExtensions
{
    /// <summary>
    /// Gets whether a widget offers the history of the property: outside edit mode, with a viewer that can show it.
    /// </summary>
    public static bool CanShow(
        [NotNullWhen(true)] this IPropertyHistoryViewer? viewer,
        [NotNullWhen(true)] RegisteredSubjectProperty? property,
        bool isEditing) =>
        !isEditing && viewer is not null && property is not null && viewer.CanShow(property);

    /// <summary>
    /// Shows the history of the property under the display name when <see cref="CanShow"/> allows it, else nothing.
    /// </summary>
    public static Task TryShowAsync(this IPropertyHistoryViewer? viewer, RegisteredSubjectProperty? property, bool isEditing, string displayName) =>
        viewer.CanShow(property, isEditing) ? viewer.ShowAsync(property, displayName) : Task.CompletedTask;
}
