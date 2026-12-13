using HomeBlaze.Authentication.Internal;
using HomeBlaze.Authentication.Roles;
using HomeBlaze.Authorization;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using AuthorizationSubject = HomeBlaze.Authorization.Authorization;

namespace HomeBlaze.Authentication.Users;

/// <summary>
/// Decides whether an acting person may make a change of users: they must be a person with an active account whose
/// policy allows <c>administer</c> on the members the change goes through (the operation, and the roles of the user it
/// changes), the change must pass the delegation rules, must not take the last full administrator away, see
/// <see cref="FullAdministrators"/>, nor the last administrator, and must assign only known roles that compile. Only a
/// full administrator makes a person an administrator or no longer one.
/// Every check denies when its input is missing. Called under the <see cref="AuthorizationChangeGate"/>.
/// </summary>
internal sealed class UserChangeRules(
    AuthorizationService authorizationService,
    RoleStore roleStore,
    AuthorizationProjection projection)
{
    /// <summary>Gets why the acting person may not add a user named <paramref name="userName"/> holding <paramref name="roles"/>, or null.</summary>
    public string? GetAddRefusal(UserState state, string actingUserId, string userName, IReadOnlyCollection<string> roles)
    {
        if (GetActor(state, actingUserId) is not { } actor)
        {
            return UserStore.ActorRefusal;
        }

        if (!MayAdminister(actor, GetMember(projection.Target, nameof(AuthorizationSubject.AddUserAsync))))
        {
            return "You are not allowed to add users.";
        }

        var newUser = new UserTarget(string.Empty, false, []);
        return GetUserNameError(state, userName)
            ?? UserDelegation.GetRefusal(actor.UserId, actor.Permissions, newUser, UserAction.SetRoles, roles)
            ?? GetRolesError(userName, roles);
    }

    /// <summary>
    /// Gets why the acting person may not make <paramref name="change"/> to <paramref name="target"/>, the user named
    /// <paramref name="userName"/> or null when there is none, or null.
    /// </summary>
    public string? GetChangeRefusal(UserState state, string actingUserId, string userName, UserEntry? target, UserChange change)
    {
        if (GetActor(state, actingUserId) is not { } actor)
        {
            return UserStore.ActorRefusal;
        }

        if (GetAccessRefusal(actor, userName, target, change) is { } accessRefusal)
        {
            return accessRefusal;
        }

        if (target!.IsBuiltIn && change.Action != UserAction.SetRoles)
        {
            return GetBuiltInRefusal(target.UserName, change.Action);
        }

        var userTarget = new UserTarget(target.Id, target.IsBuiltIn, target.Roles);
        return GetAdministratorChangeRefusal(actor, change)
            ?? UserDelegation.GetRefusal(actor.UserId, actor.Permissions, userTarget, change.Action, change.Roles)
            ?? (change.Roles is { } roles ? GetRolesError(target.UserName, roles) : null)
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

        if (!actor.Permissions.Principal.IsFullAdministrator)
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
    /// <c>administer</c>.
    /// </summary>
    public string? GetOwnChangeRefusal(UserState state, string userId) =>
        GetActor(state, userId) is null || state.ById[userId].MustChangePassword ? UserStore.OwnAccountRefusal : null;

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

    // An actor is a person: a user who exists, is not built in and is not locked by an administrator. A lockout after
    // failed sign-ins only stops guessing the password, so it neither refuses a session that is signed in already nor
    // lets anyone who fails to sign in as a user take administration away from them.
    private ActingUser? GetActor(UserState state, string actingUserId)
    {
        if (!state.ById.TryGetValue(actingUserId, out var user) || user.IsBuiltIn || user.IsLockedByAdministrator)
        {
            return null;
        }

        return new ActingUser(user.Id, PrincipalPermissions.Create(authorizationService, user.Roles, PrincipalKind.Person));
    }

    private static bool MayAdminister(ActingUser actor, RegisteredSubjectProperty? member) =>
        member is not null &&
        actor.Permissions.Principal.Error is null &&
        actor.Permissions.Principal.Policy.IsAllowed(member, AuthorizationActions.Administer);

    private static string GetBuiltInRefusal(string userName, UserAction action) => action switch
    {
        UserAction.SetDisplayName => $"The built-in user '{userName}' has no display name.",
        UserAction.SetAdministrator or UserAction.ClearAdministrator => $"The built-in user '{userName}' cannot be an administrator.",
        _ => $"The built-in user '{userName}' cannot be removed, locked or have its password reset."
    };

    // Only a full administrator changes the flag, so that delegated user management never hands out administration.
    private static string? GetAdministratorChangeRefusal(ActingUser actor, UserChange change) =>
        change.Action is UserAction.SetAdministrator or UserAction.ClearAdministrator && !actor.Permissions.Principal.IsFullAdministrator
            ? "Only a full administrator can change whether a user is an administrator."
            : null;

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

    private string? GetLastAdministratorRefusal(UserState state, UserEntry target, UserChange change) =>
        GetLastFullAdministratorRefusal(state, target, change) ?? GetLastFlagHolderRefusal(state, target, change);

    // Only removing, locking or setting the roles of a person can take a full administrator away.
    private string? GetLastFullAdministratorRefusal(UserState state, UserEntry target, UserChange change)
    {
        if (target.IsBuiltIn || change.Action is not (UserAction.Remove or UserAction.Lock or UserAction.SetRoles))
        {
            return null;
        }

        var roles = roleStore.GetCustomRoles();
        return FullAdministrators.GetRemovalError(authorizationService, roles, roles, state.PersonRoleSets, GetCandidatePeople(state, target, change));
    }

    // Counts the people with the flag, whatever their roles: while an unlocked one exists, a change must leave one; while
    // only locked ones exist, it must leave one of them; while none exists, nothing is refused. Only removing or locking
    // an administrator, or clearing their flag, can take one away.
    private static string? GetLastFlagHolderRefusal(UserState state, UserEntry target, UserChange change)
    {
        if (!TakesAdministratorAway(target, change) || state.HasOtherAdministrator(target.Id, includeLocked: false))
        {
            return null;
        }

        if (!target.IsLockedByAdministrator)
        {
            return "This change would leave no unlocked administrator; make another user an administrator first.";
        }

        // Only locked administrators exist; locking one of them again keeps them.
        return change.Action == UserAction.Lock || state.HasOtherAdministrator(target.Id, includeLocked: true)
            ? null
            : "This change would leave no administrator; make another user an administrator first.";
    }

    private static bool TakesAdministratorAway(UserEntry target, UserChange change) =>
        target.IsPersonAdministrator && change.Action is UserAction.Remove or UserAction.Lock or UserAction.ClearAdministrator;

    private static List<PersonRoleSet> GetCandidatePeople(UserState state, UserEntry target, UserChange change)
    {
        var people = new List<PersonRoleSet>(state.PersonRoleSets.Length);
        foreach (var user in state.ById.Values)
        {
            if (user.IsBuiltIn)
            {
                continue;
            }

            if (user.Id != target.Id)
            {
                people.Add(user.ToPersonRoleSet());
            }
            else if (change.Action == UserAction.Lock)
            {
                people.Add(new PersonRoleSet(user.Roles, IsLockedByAdministrator: true));
            }
            else if (change.Action == UserAction.SetRoles)
            {
                people.Add(new PersonRoleSet(change.Roles ?? [], user.IsLockedByAdministrator));
            }
        }

        return people;
    }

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
