using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Services;
using HomeBlaze.Storage.Abstractions;
using HomeBlaze.Storage.Files;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Storage.Blazor;

/// <summary>Whether the viewer may change what the editors of a subject or a file change.</summary>
public static class EditPermissions
{
    /// <summary>
    /// Gets whether the viewer may change the content of a file, for a Markdown page every block and the raw file:
    /// administer the member of the folder that holds the file, see
    /// <see cref="UserPermissionsExtensions.CanAdministerHoldingMembers"/>. Ask it again before every save, so that a
    /// cleared administrator setting stops an open editor. False for a subject that is no file.
    /// </summary>
    public static bool CanAdministerFileContent(this IUserPermissions permissions, IInterceptorSubject file) =>
        file is IStorageFile && permissions.CanAdministerHoldingMembers(file);

    /// <summary>
    /// Gets whether the viewer may change the text and the layout blocks of a Markdown page through
    /// <see cref="MarkdownFile.ReplaceContentAsync"/>: run it and read <see cref="MarkdownFile.Content"/>, as the operation
    /// checks on every call; and read and run <see cref="MarkdownFile.ReadRawContent"/>, whose text the editor then shows.
    /// False for any other subject.
    /// </summary>
    public static bool CanEditPageText(this IUserPermissions permissions, IInterceptorSubject file) =>
        file is MarkdownFile markdownFile &&
        markdownFile.TryGetMethodMember(nameof(MarkdownFile.ReplaceContentAsync)) is { } replaceMember &&
        permissions.CanInvoke(replaceMember) &&
        TryGetContentMember(markdownFile) is { } contentMember && permissions.CanRead(contentMember) &&
        markdownFile.TryGetMethodMember(nameof(MarkdownFile.ReadRawContent)) is { } readMember &&
        permissions.CanRead(readMember) && permissions.CanInvoke(readMember);

    /// <summary>Gets the member that holds the content of a Markdown file.</summary>
    private static RegisteredSubjectProperty? TryGetContentMember(MarkdownFile file) =>
        file.TryGetRegisteredSubject()?.TryGetProperty(nameof(MarkdownFile.Content));

    /// <summary>
    /// Gets the member of the folder that holds the file, which <see cref="CanAdministerFileContent"/> checks, or null
    /// when the file has no single parent.
    /// </summary>
    internal static RegisteredSubjectProperty? TryGetHoldingMember(IInterceptorSubject file) =>
        file.TryGetRegisteredSubject()?.Parents is [var parent] ? parent.Property : null;

    /// <summary>
    /// Gets whether the viewer may use the editor of the subject: change the content of a file, see
    /// <see cref="CanAdministerFileContent"/>, or the text and the layout blocks of a Markdown page, see
    /// <see cref="CanEditPageText"/>; for any other subject, see
    /// <see cref="RegisteredSubjectMethodExtensions.CanOpenSubjectEditor"/>.
    /// </summary>
    /// <param name="permissions">The permissions of the viewer.</param>
    /// <param name="subject">The subject to edit.</param>
    /// <param name="hasEditComponent">Whether the subject has an edit component, which alone saves through its edit operation.</param>
    public static bool CanOpenEditor(this IUserPermissions permissions, IInterceptorSubject subject, bool hasEditComponent)
    {
        if (subject is IStorageFile)
        {
            return permissions.CanAdministerFileContent(subject) || permissions.CanEditPageText(subject);
        }

        return permissions.CanOpenSubjectEditor(subject, hasEditComponent);
    }
}
