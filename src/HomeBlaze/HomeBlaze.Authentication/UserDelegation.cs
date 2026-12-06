using HomeBlaze.Authorization;
using HomeBlaze.Authorization.Abstractions;

namespace HomeBlaze.Authentication;

/// <summary>The user being changed, with the roles assigned to them.</summary>
internal sealed record UserTarget(string UserId, bool IsBuiltIn, IReadOnlyCollection<string> Roles);

/// <summary>A change of a user that the delegation rules check.</summary>
internal enum UserAction
{
    /// <summary>Changing the roles of the user.</summary>
    SetRoles,

    /// <summary>Removing the user.</summary>
    Remove,

    /// <summary>Locking the user.</summary>
    Lock,

    /// <summary>Resetting the password of the user.</summary>
    Reset,

    /// <summary>Unlocking the user.</summary>
    Unlock,

    /// <summary>Setting the display name of the user.</summary>
    SetDisplayName
}

/// <summary>
/// The rules for a person who manages users: nobody resets their own password. A person who is not a full administrator
/// also assigns and removes only roles they hold, never changes their own account, never acts on a user holding a role
/// they do not hold, and never touches built-in users.
/// Every person, full administrators included, follows <see cref="RoleDelegation"/>: the user they act on and the roles
/// they assign hold each of their roles with deny rules, except for a change that only takes access away: locking,
/// removing, or changing the roles to none or to a subset of the role closure the user holds that keeps the roles with
/// deny rules of the person that the user holds.
/// </summary>
internal static class UserDelegation
{
    /// <summary>The refusal of resetting one's own password, which everybody gets.</summary>
    public const string OwnPasswordResetRefusal = "You cannot reset your own password. Change it in the user menu under Account > Change your password.";

    /// <summary>Gets why <paramref name="actor"/> may not do <paramref name="action"/> on <paramref name="target"/>, or null.</summary>
    /// <param name="actorUserId">The id of the person who changes the user.</param>
    /// <param name="actor">The permissions of the person who changes the user, a <see cref="PrincipalKind.Person"/>.</param>
    /// <param name="target">The user, with the roles they hold before the change; a user to add holds none.</param>
    /// <param name="action">The change.</param>
    /// <param name="newRoles">The roles the change assigns, or null when it assigns none.</param>
    public static string? GetRefusal(
        string actorUserId, PrincipalPermissions actor, UserTarget target, UserAction action, IReadOnlyCollection<string>? newRoles)
    {
        var isOwnAccount = string.Equals(actorUserId, target.UserId, StringComparison.Ordinal);
        // The reset would end the session of the person before its initial password is shown, leaving them with neither.
        if (isOwnAccount && action == UserAction.Reset)
        {
            return OwnPasswordResetRefusal;
        }

        var onTarget = actor.GetActThrough(target.Roles);
        var onNewRoles = newRoles is null ? new ActThroughResult(true, [], []) : actor.GetActThrough(newRoles);
        return (actor.IsFullAdministrator ? null : GetManagerRefusal(target, action, isOwnAccount, onTarget, onNewRoles))
            ?? GetDenyRulesRefusal(actor, target, action, newRoles, onTarget, onNewRoles);
    }

    private static string? GetManagerRefusal(
        UserTarget target, UserAction action, bool isOwnAccount, ActThroughResult onTarget, ActThroughResult onNewRoles)
    {
        if (target.IsBuiltIn)
        {
            return "Only a full administrator can change the built-in users.";
        }

        if (isOwnAccount)
        {
            return action == UserAction.SetRoles ? "You cannot change your own roles." : "You cannot do this to your own account.";
        }

        return GetMissingRefusal("This user holds roles you do not hold:", onTarget.MissingRoles)
            ?? (action == UserAction.SetRoles ? GetMissingRefusal("You can assign only roles you hold. Not held:", onNewRoles.MissingRoles) : null);
    }

    private static string? GetDenyRulesRefusal(
        PrincipalPermissions actor, UserTarget target, UserAction action, IReadOnlyCollection<string>? newRoles, ActThroughResult onTarget, ActThroughResult onNewRoles)
    {
        // A user can do less after such a change than before, so the person cannot escape their deny rules through it.
        if (OnlyTakesAccessAway(actor, target, action, newRoles))
        {
            return null;
        }

        return GetMissingRefusal("This user does not hold your roles with deny rules:", onTarget.MissingRolesWithDenyRules)
            ?? GetMissingRefusal("The assigned roles must include your roles with deny rules:", onNewRoles.MissingRolesWithDenyRules);
    }

    private static string? GetMissingRefusal(string text, IReadOnlyList<string> missingRoles) =>
        missingRoles.Count > 0 ? $"{text} {string.Join(", ", missingRoles)}." : null;

    private static bool OnlyTakesAccessAway(PrincipalPermissions actor, UserTarget target, UserAction action, IReadOnlyCollection<string>? newRoles)
    {
        switch (action)
        {
            case UserAction.Lock or UserAction.Remove:
                return true;

            case UserAction.SetRoles when newRoles is not null:
                var newRoleClosure = actor.GetRoleClosure(newRoles);
                if (newRoleClosure.Count == 0)
                {
                    return true;
                }

                var targetRoleClosure = actor.GetRoleClosure(target.Roles);
                foreach (var role in newRoleClosure)
                {
                    if (!targetRoleClosure.Contains(role))
                    {
                        return false;
                    }
                }

                // Dropping a role with deny rules lifts its deny rules from the user, which grants access.
                foreach (var role in actor.RolesWithDenyRules)
                {
                    if (targetRoleClosure.Contains(role) && !newRoleClosure.Contains(role))
                    {
                        return false;
                    }
                }

                return true;

            default:
                return false;
        }
    }
}
