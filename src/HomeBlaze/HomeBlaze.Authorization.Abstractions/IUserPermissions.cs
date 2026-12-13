using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Authorization.Abstractions;

/// <summary>
/// What the principal it answers for may see and do: a person of the current circuit or request, an agent, an <c>/mcp</c> client or an automation. Scoped per circuit and per request; the default registration denies everything. The answers of one instance come from one snapshot of the person, so that they never belong to different people. Its member questions include the visibility of the member's subject (see <see cref="IsVisible"/>): a member of a subject that is not visible is neither read, written nor run. This differs from <c>AuthorizationPolicy</c>, where browsing and direct access are separate questions. Writing never requires reading.
/// </summary>
public interface IUserPermissions
{
    /// <summary>Raised when the answers may have changed, such as after a role change; components render again. By default never raised.</summary>
    event Action? Changed
    {
        add
        {
            // Answers that never change raise nothing.
            _ = value;
        }

        remove
        {
            // Nothing was subscribed.
            _ = value;
        }
    }

    /// <summary>
    /// Whether the user is a full administrator: a signed-in person with the administrator setting, as the user store holds
    /// it now, whose roles compile. A full administrator may do every action on every member that neither their roles nor
    /// the system rules deny, which includes the administration the system rules reserve for administrators (see
    /// <see cref="CanAdminister"/>), and act through every principal (see <see cref="GetActThrough"/>).
    /// </summary>
    bool IsFullAdministrator { get; }

    /// <summary>Whether the user may read the value of <paramref name="member"/>; false when its subject is not visible.</summary>
    bool CanRead(RegisteredSubjectProperty member);

    /// <summary>
    /// Gets the value of <paramref name="member"/> as the user is shown it, such as one that leaves out what the user may
    /// not see, for a member <see cref="CanRead"/> allows. By default, its value as it is.
    /// </summary>
    object? GetValue(RegisteredSubjectProperty member) => member.GetValue();

    /// <summary>
    /// Whether the user may change the value of <paramref name="member"/>; a configuration member and a member that holds
    /// subjects only as an administrator; false when its subject is not visible.
    /// </summary>
    bool CanWrite(RegisteredSubjectProperty member);

    /// <summary>
    /// Whether the user may write the metadata of <paramref name="subject"/>, or of its property
    /// <paramref name="propertyName"/>, whether or not it exists yet: as <see cref="CanWrite"/> answers for the member that
    /// holds it or, while there is none, for the one the first write adds; false when the subject is not visible. It adds
    /// nothing to the subject. False when there can be no such metadata (see <see cref="MetadataTargets.CanHaveMetadata"/>).
    /// </summary>
    bool CanWriteMetadata(RegisteredSubject subject, string? propertyName);

    /// <summary>Whether the user may run the method of <paramref name="member"/> (<c>execute</c>); one that requires administration only as an administrator; false when its subject is not visible.</summary>
    bool CanInvoke(RegisteredSubjectProperty member);

    /// <summary>
    /// Whether the user may edit the page whose content is <paramref name="member"/>, as the action <c>edit</c> allows:
    /// change its text and its layout blocks, while every other block stays as it is; false when its subject is not
    /// visible.
    /// </summary>
    bool CanEdit(RegisteredSubjectProperty member);

    /// <summary>
    /// Whether the user may administer <paramref name="member"/>, such as change a setting or delete a subject that only an
    /// administrator changes: they are a full administrator, see <see cref="IsFullAdministrator"/>, and may do the action
    /// the member's administration needs, run a method (<see cref="CanInvoke"/>) and write any other member
    /// (<see cref="CanWrite"/>); a member of the authorization, a role or a user, which change only through their
    /// operations, they need only read (<see cref="CanRead"/>). Ask it for the member that is changed.
    /// </summary>
    bool CanAdminister(RegisteredSubjectProperty member);

    /// <summary>Whether the user may read the recorded history of <paramref name="member"/>, which requires <see cref="CanRead"/>.</summary>
    bool CanReadHistory(RegisteredSubjectProperty member);

    /// <summary>Whether the subject is visible: some member is readable and a readable chain of parents leads to a root.</summary>
    bool IsVisible(RegisteredSubject subject);

    /// <summary>
    /// Whether the user may act through a principal holding <paramref name="roles"/>, such as chat with an agent: they hold
    /// every one of the roles, counting the roles they include (a full administrator holds every role), and the roles,
    /// counting the roles they include, include each role of the user with deny rules, so that the principal cannot do
    /// what those rules deny the user. For an empty set, allowed only for a full administrator, and nothing is missing.
    /// </summary>
    /// <param name="roles">The role names, compared ordinally.</param>
    ActThroughResult GetActThrough(IReadOnlyCollection<string> roles);
}
