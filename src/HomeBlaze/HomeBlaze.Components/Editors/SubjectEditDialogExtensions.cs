using HomeBlaze.Components.Abstractions.Attributes;
using HomeBlaze.Services.Components;
using Namotion.Interceptor;

namespace HomeBlaze.Components.Editors;

/// <summary>
/// Decides whether a subject has an edit dialog.
/// </summary>
public static class SubjectEditDialogExtensions
{
    /// <summary>
    /// Gets whether <paramref name="subject"/> has an edit dialog: an edit component is registered for its type, or the
    /// generated properties editor that the dialog falls back to has a field for it, a [Configuration] property with a
    /// setter that is no slot and cannot hold subjects.
    /// </summary>
    public static bool HasEditDialog(this SubjectComponentRegistry registry, IInterceptorSubject subject)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(subject);

        return registry.HasComponent(subject.GetType(), SubjectComponentType.Edit) ||
            ConfigurationPropertiesEditor.HasEditableProperties(subject);
    }
}
