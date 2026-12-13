using HomeBlaze.Authentication.Internal;
using HomeBlaze.Authorization;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using AuthorizationSubject = HomeBlaze.Authorization.Authorization;

namespace HomeBlaze.Authentication.Users;

/// <summary>
/// Decides whether an acting person may make a change of users: they must be a person with an active account who need not
/// change their password, and a full administrator who may administer the members the change goes through (the
/// operation, and the roles of the user it changes), see <see cref="PrincipalPermissions.CanAdminister"/>; the change
/// must not reset their own password, must not take the last unlocked administrator away, and must assign only known
/// roles that compile.
/// Every check denies when its input is missing. Called under the <see cref="AuthorizationChangeGate"/>.
/// </summary>
internal sealed class UserChangeRules(
    AuthorizationService authorizationService,
    RoleStore roleStore,
    AuthorizationProjection projection)
{
    /// <summary>The refusal of every change of users by a person who is not a full administrator.</summary>
    public const string AdministratorRefusal = "Only a full administrator can manage users.";

    /// <summary>The refusal of resetting one's own password, which full administrators get as well.</summary>
    public const string OwnPasswordResetRefusal = "You cannot reset your own password. Change it in the user menu under Account > Change your password.";

    /// <summary>Gets why the acting person may not add a user named <paramref name="userName"/> holding <paramref name="roles"/>, or null.</summary>
    public string? GetAddRefusal(UserState state, string actingUserId, string userName, IReadOnlyCollection<string> roles)
    {
        if (GetAdministrator(state, actingUserId, out var refusal) is not { } actor)
        {
            return refusal;
        }

        if (!MayAdminister(actor, GetMember(projection.Target, nameof(AuthorizationSubject.AddUserAsync))))
        {
            return "You are not allowed to add users.";
        }

        return GetUserNameError(state, userName) ?? GetRolesError(userName, roles);
    }

    /// <summary>
    /// Gets why the acting person may not make <paramref name="change"/> to <paramref name="target"/>, the user named
    /// <paramref name="userName"/> or null when there is none, or null.
    /// </summary>
    public string? GetChangeRefusal(UserState state, string actingUserId, string userName, UserEntry? target, UserChange change)
    {
        if (GetAdministrator(state, actingUserId, out var refusal) is not { } actor)
        {
            return refusal;
        }

        if (GetAccessRefusal(actor, userName, target, change) is { } accessRefusal)
        {
            return accessRefusal;
        }

        if (target!.IsBuiltIn && change.Action != UserAction.SetRoles)
        {
            return GetBuiltInRefusal(target.UserName, change.Action);
        }

        // The reset would end the session of the person before its initial password is shown, leaving them with neither.
        if (change.Action == UserAction.Reset && string.Equals(actor.UserId, target.Id, StringComparison.Ordinal))
        {
            return OwnPasswordResetRefusal;
        }

        return (change.Roles is { } roles ? GetRolesError(target.UserName, roles) : null)
            ?? GetLastAdministratorRefusal(state, target, change);
    }

    /// <summary>
    /// Gets why the acting person may not create or revoke the key of <paramref name="mcpUser"/>, the built-in user
    /// <see cref="NameRules.McpUserName"/> or null when there is none, or null. Only a full administrator may.
    /// </summary>
    public string? GetMcpKeyRefusal(UserState state, string actingUserId, UserEntry? mcpUser, bool create)
    {
        if (GetActor(state, actingUserId) is not { } actor)
        {
            return UserStore.ActorRefusal;
        }

        if (!actor.Permissions.IsFullAdministrator)
        {
            return $"Only a full administrator can manage the key of the built-in user '{NameRules.McpUserName}'.";
        }

        if (mcpUser is null)
        {
            return $"The user '{NameRules.McpUserName}' does not exist.";
        }

        var user = projection.Target?.Users.GetValueOrDefault(mcpUser.UserName);
        var methodName = create ? nameof(User.CreateKeyAsync) : nameof(User.RevokeKeyAsync);
        return MayAdminister(actor, GetMember(user, methodName))
            ? null
            : GetNotAllowedRefusal(mcpUser.UserName);
    }

    /// <summary>
    /// Gets why the person with <paramref name="userId"/> may not change their own account, or null: they must be a person
    /// with an active account who does not have to change their password first. Changing one's own account needs no
    /// administration.
    /// </summary>
    public string? GetOwnChangeRefusal(UserState state, string userId) =>
        GetActor(state, userId) is null ? UserStore.OwnAccountRefusal : null;

    /// <summary>
    /// Whether the person with <paramref name="userId"/> may manage users and roles: a person with an active account who
    /// need not change their password and is a full administrator, see <see cref="PrincipalPolicy.IsFullAdministrator"/>.
    /// </summary>
    public bool IsActingAdministrator(UserState state, string userId) => GetAdministrator(state, userId, out _) is not null;

    // The acting person when they are a full administrator, else null with the refusal.
    private ActingUser? GetAdministrator(UserState state, string actingUserId, out string refusal)
    {
        var actor = GetActor(state, actingUserId);
        if (actor is null)
        {
            refusal = UserStore.ActorRefusal;
            return null;
        }

        refusal = AdministratorRefusal;
        return actor.Permissions.IsFullAdministrator ? actor : null;
    }

    // Whether a user exists is told only to a person who may manage the users.
    private string? GetAccessRefusal(ActingUser actor, string userName, UserEntry? target, UserChange change)
    {
        if (target is null)
        {
            return MayAdminister(actor, projection.Target?.TryGetRegisteredSubject()?.TryGetProperty(nameof(AuthorizationSubject.Users)))
                ? $"The user '{userName}' does not exist."
                : GetNotAllowedRefusal(userName);
        }

        var user = projection.Target?.Users.GetValueOrDefault(target.UserName);
        return MayAdminister(actor, user?.TryGetRegisteredSubject()?.TryGetProperty(nameof(User.Roles))) &&
            MayAdminister(actor, GetMember(user, GetOperationMethodName(change)))
                ? null
                : GetNotAllowedRefusal(target.UserName);
    }

    // An actor is a person: a user who exists, is not built in, is not locked by an administrator and need not change
    // their password, the gates under which the policy inputs give a person their roles and setting. A lockout after
    // failed sign-ins only stops guessing the password, so it neither refuses a session that is signed in already nor
    // lets anyone who fails to sign in as a user take administration away from them.
    private ActingUser? GetActor(UserState state, string actingUserId)
    {
        if (!state.ById.TryGetValue(actingUserId, out var user) || user.IsBuiltIn || user.IsLockedByAdministrator || user.MustChangePassword)
        {
            return null;
        }

        return new ActingUser(user.Id, PrincipalPermissions.Create(authorizationService, user.Roles, PrincipalKind.Person, user.IsPersonAdministrator));
    }

    private static bool MayAdminister(ActingUser actor, RegisteredSubjectProperty? member) =>
        member is not null && actor.Permissions.CanAdminister(member);

    private static string GetBuiltInRefusal(string userName, UserAction action) => action switch
    {
        UserAction.SetDisplayName => $"The built-in user '{userName}' has no display name.",
        UserAction.SetAdministrator or UserAction.ClearAdministrator => $"The built-in user '{userName}' cannot be an administrator.",
        _ => $"The built-in user '{userName}' cannot be removed, locked or have its password reset."
    };

    private static string GetNotAllowedRefusal(string userName) => $"You are not allowed to manage the user '{userName}'.";

    // A method property is named after its method without the Async suffix.
    private static RegisteredSubjectProperty? GetMember(IInterceptorSubject? subject, string methodName) =>
        subject?.TryGetRegisteredSubject()?.TryGetProperty(methodName[..^"Async".Length]);

    private static string GetOperationMethodName(UserChange change) => change.Action switch
    {
        UserAction.Remove => nameof(User.RemoveAsync),
        UserAction.Reset => nameof(User.ResetPasswordAsync),
        UserAction.Lock => nameof(User.LockAsync),
        UserAction.Unlock => nameof(User.UnlockAsync),
        UserAction.SetDisplayName => nameof(User.SetDisplayNameAsync),
        UserAction.SetAdministrator or UserAction.ClearAdministrator => nameof(User.SetAdministratorAsync),
        _ => nameof(User.SetRolesAsync)
    };

    // Counts the unlocked people with the flag, whatever their roles. Only removing or locking an administrator, or
    // clearing their flag, can take one away; as the actor is an unlocked administrator, this refuses only the actor's
    // own change while nobody else is one.
    private static string? GetLastAdministratorRefusal(UserState state, UserEntry target, UserChange change) =>
        TakesAdministratorAway(target, change) && !state.HasOtherUnlockedAdministrator(target.Id)
            ? "This change would leave no unlocked administrator; make another user an administrator first."
            : null;

    private static bool TakesAdministratorAway(UserEntry target, UserChange change) =>
        target.IsPersonAdministrator && change.Action is UserAction.Remove or UserAction.Lock or UserAction.ClearAdministrator;

    private static string? GetUserNameError(UserState state, string userName)
    {
        if (NameRules.GetNameError(userName, "user name") is { } error)
        {
            return error;
        }

        if (NameRules.IsBuiltInUserName(userName))
        {
            return $"The user name '{userName}' is reserved for a built-in user.";
        }

        return state.ByName.ContainsKey(userName) ? $"A user named '{userName}' already exists." : null;
    }

    private string? GetRolesError(string userName, IReadOnlyCollection<string> roles)
    {
        foreach (var role in roles)
        {
            if (string.IsNullOrWhiteSpace(role))
            {
                return "A role name cannot be empty.";
            }

            if (!roleStore.RoleExists(role))
            {
                return $"Unknown role: {role}";
            }
        }

        // A role set that does not compile would leave the user with nothing allowed.
        return roles.Count > 0 && authorizationService.GetPolicy(roles, NameRules.GetPrincipalKind(userName)).Error is { } error ? error : null;
    }

    private sealed record ActingUser(string UserId, PrincipalPermissions Permissions);
}
