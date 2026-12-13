using HomeBlaze.Authorization;

namespace HomeBlaze.Authentication.Users;

/// <summary>
/// The rules for a person who manages users: nobody resets their own password. A person who is not a full administrator
/// also assigns and removes only roles they hold, never changes their own account, never acts on a user holding a role
/// they do not hold, and never touches built-in users or administrators.
/// Every person, full administrators included, follows <see cref="RoleDelegation"/>: the user they act on and the roles
/// they assign hold each of their roles with deny rules, except for a change that only takes access away: locking,
/// removing, taking the administrator flag away, or changing the roles to none or to a subset of the role closure the
/// user holds that keeps the roles with deny rules of the person that the user holds.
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

        var onTarget = CheckRoles(actor.Principal, target.Roles);
        var onNewRoles = newRoles is null ? RoleCheck.None : CheckRoles(actor.Principal, newRoles);
        return (actor.Principal.IsFullAdministrator ? null : GetManagerRefusal(target, action, isOwnAccount, onTarget, onNewRoles))
            ?? GetDenyRulesRefusal(actor, target, action, newRoles, onTarget, onNewRoles);
    }

    private static string? GetManagerRefusal(
        UserTarget target, UserAction action, bool isOwnAccount, RoleCheck onTarget, RoleCheck onNewRoles)
    {
        if (target.IsBuiltIn)
        {
            return "Only a full administrator can change the built-in users.";
        }

        // An administrator holds more than any role gives, so a manager who could reset their password could take it.
        if (target.IsAdministrator)
        {
            return "Only a full administrator can change an administrator.";
        }

        if (isOwnAccount)
        {
            return action == UserAction.SetRoles ? "You cannot change your own roles." : "You cannot do this to your own account.";
        }

        return FormatRefusal("This user holds roles you do not hold:", onTarget.MissingRoles)
            ?? (action == UserAction.SetRoles ? FormatRefusal("You can assign only roles you hold. Not held:", onNewRoles.MissingRoles) : null);
    }

    private static string? GetDenyRulesRefusal(
        PrincipalPermissions actor, UserTarget target, UserAction action, IReadOnlyCollection<string>? newRoles, RoleCheck onTarget, RoleCheck onNewRoles)
    {
        // A user can do less after such a change than before, so the person cannot escape their deny rules through it.
        if (OnlyTakesAccessAway(actor, target, action, newRoles))
        {
            return null;
        }

        return FormatRefusal("This user does not hold your roles with deny rules:", onTarget.MissingRolesWithDenyRules)
            ?? FormatRefusal("The assigned roles must include your roles with deny rules:", onNewRoles.MissingRolesWithDenyRules);
    }

    // The roles the actor does not hold, counting the roles they include (none for a full administrator), and the roles of
    // the actor with deny rules that the roles, counting the roles they include, lack.
    private static RoleCheck CheckRoles(PrincipalPolicy actor, IReadOnlyCollection<string> roles)
    {
        List<string>? missingRoles = null;
        if (!actor.IsFullAdministrator)
        {
            foreach (var role in roles)
            {
                if (!actor.RoleClosure.Contains(role))
                {
                    (missingRoles ??= []).Add(role);
                }
            }
        }

        var missingRolesWithDenyRules = actor.RolesWithDenyRules.Count == 0
            ? []
            : RoleDelegation.GetMissingRolesWithDenyRules(actor.RolesWithDenyRules, actor.GetRoleClosure(roles));
        return new RoleCheck(missingRoles ?? [], missingRolesWithDenyRules);
    }

    private static string? FormatRefusal(string text, IReadOnlyList<string> roles) =>
        roles.Count > 0 ? $"{text} {string.Join(", ", roles)}." : null;

    private readonly record struct RoleCheck(IReadOnlyList<string> MissingRoles, IReadOnlyList<string> MissingRolesWithDenyRules)
    {
        public static RoleCheck None { get; } = new([], []);
    }

    private static bool OnlyTakesAccessAway(PrincipalPermissions actor, UserTarget target, UserAction action, IReadOnlyCollection<string>? newRoles)
    {
        switch (action)
        {
            case UserAction.Lock or UserAction.Remove or UserAction.ClearAdministrator:
                return true;

            case UserAction.SetRoles when newRoles is not null:
                var newRoleClosure = actor.Principal.GetRoleClosure(newRoles);
                if (newRoleClosure.Count == 0)
                {
                    return true;
                }

                var targetRoleClosure = actor.Principal.GetRoleClosure(target.Roles);
                foreach (var role in newRoleClosure)
                {
                    if (!targetRoleClosure.Contains(role))
                    {
                        return false;
                    }
                }

                // Dropping a role with deny rules lifts its deny rules from the user, which grants access.
                foreach (var role in actor.Principal.RolesWithDenyRules)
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
