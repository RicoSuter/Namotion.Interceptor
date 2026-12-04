using HomeBlaze.Authorization;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Services;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Automation.Runtime;

/// <summary>
/// The permissions of an automation under the policy of its roles, which an operation it calls gets when it takes
/// <see cref="IUserPermissions"/>, so that the operation checks what it changes, such as SetMetadata. An automation
/// holds no role through which anyone acts and never administers.
/// </summary>
internal sealed class AutomationPermissions(AuthorizationPolicy policy) : IUserPermissions
{
    /// <summary>Never raised: the policy of an action does not change.</summary>
    public event Action? Changed
    {
        add
        {
            // Nothing to subscribe to: the answers never change.
        }

        remove
        {
            // Nothing was subscribed.
        }
    }

    public bool CanRead(RegisteredSubjectProperty member) => policy.CanRead(member);

    public bool CanWrite(RegisteredSubjectProperty member) => policy.CanWrite(member);

    public bool CanWriteMetadata(RegisteredSubject subject, string? propertyName) => policy.CanWriteMetadata(subject, propertyName);

    // Administration needs administer, which the system rules deny to every automation.
    public bool CanInvoke(RegisteredSubjectProperty member) =>
        member.TryGetMethodMetadata() is { RequiresAdministration: false } && policy.IsAllowed(member, AuthorizationActions.Execute);

    public bool CanAdminister(RegisteredSubjectProperty member) => false;

    public bool CanReadHistory(RegisteredSubjectProperty member) => CanRead(member) && policy.IsAllowed(member, AuthorizationActions.History);

    public bool CanShow(RegisteredSubject subject) => policy.IsVisible(subject);

    public bool HoldsAllRoles(IReadOnlyCollection<string> roles) => false;

    public bool CanActThrough(IReadOnlyCollection<string> roles) => false;

    public IReadOnlyList<string> GetRolesWithDenyRulesMissingFrom(IReadOnlyCollection<string> roles) => [];
}
