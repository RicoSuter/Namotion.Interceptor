using Namotion.Interceptor;

namespace HomeBlaze.Components.Abstractions;

/// <summary>
/// Lets the user edit the configuration of a subject in a dialog of the host.
/// </summary>
public interface ISubjectEditService
{
    /// <summary>
    /// Shows the dialog that edits the subject with its registered edit component or the generated properties editor.
    /// </summary>
    /// <param name="subject">The subject to edit.</param>
    /// <param name="title">The title of the dialog.</param>
    /// <param name="editorParameters">
    /// Extra parameters for the registered edit component, or null. Pass them only for a subject whose edit component
    /// declares every entry, as Blazor throws for an unknown parameter.
    /// </param>
    /// <returns>
    /// A task that completes when the dialog is closed, with true when the changes were saved and false when they were discarded.
    /// </returns>
    /// <remarks>
    /// The dialog shows the configuration to whoever opens it and refuses only to save it. Offer it only to a user who may
    /// administer the configuration of the subject, run its edit operation or, for a file, change its content.
    /// </remarks>
    Task<bool> EditAsync(
        IInterceptorSubject subject, string title, IReadOnlyDictionary<string, object?>? editorParameters = null);
}
