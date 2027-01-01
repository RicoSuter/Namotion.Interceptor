using HomeBlaze.Services;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry;

namespace HomeBlaze.Authorization.Internal;

/// <summary>
/// Adds, edits, renames and deletes custom roles. Each change assigns a changed copy of <see cref="Authorization.Roles"/>
/// once, with a new <see cref="Role"/> in place of a changed one, so that nothing sees a part of it. A role that the
/// <see cref="Authorization"/> no longer holds was changed since, which refuses every change made through it.
/// </summary>
internal static class RoleEdits
{
    public const string ChangedMessage =
        "The role was changed, renamed or deleted, or its file was reloaded, since it was opened. Open it again and repeat the change.";

    public const string DetachedAuthorizationMessage = "The Authorization subject is not part of the graph. It may have been deleted.";

    // Held from reading the roles until they are assigned, so that no other role edit lands in between, and never across
    // an await. A reload of the file assigns the roles without it, so one that lands in between can still be overwritten.
    private static readonly Lock EditLock = new();

    public static async Task AddAsync(Authorization authorization, string name, RootManager rootManager)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(rootManager);

        var roleName = name.Trim();
        lock (EditLock)
        {
            // A detached Authorization is no longer registered, and one in the graph is never its root, so it has a parent.
            if (authorization.TryGetRegisteredSubject() is not { Parents.Length: > 0 })
            {
                throw new InvalidOperationException(DetachedAuthorizationMessage);
            }

            var roles = authorization.Roles;
            ThrowIfInvalid(roleName, roles);
            authorization.Roles = new Dictionary<string, Role>(roles ?? new Dictionary<string, Role>(), StringComparer.Ordinal)
            {
                [roleName] = new()
            };
        }

        await PersistAsync(authorization, rootManager, $"The role '{roleName}' was added");
    }

    public static Role Edit(
        Authorization authorization,
        Role role,
        IReadOnlyList<string> includes,
        IReadOnlyList<PermissionRule> allow,
        IReadOnlyList<PermissionRule> deny,
        AuthorizationService authorizationService)
    {
        ArgumentNullException.ThrowIfNull(role);
        ArgumentNullException.ThrowIfNull(includes);
        ArgumentNullException.ThrowIfNull(allow);
        ArgumentNullException.ThrowIfNull(deny);
        ArgumentNullException.ThrowIfNull(authorizationService);

        var edited = new Role { Includes = [.. includes], Allow = [.. allow], Deny = [.. deny] };
        lock (EditLock)
        {
            var (holder, name, roles) = GetHolder(role);
            if (!ReferenceEquals(holder, authorization))
            {
                throw new InvalidOperationException(ChangedMessage);
            }

            authorization.Roles = ReplaceRole(roles, role, name, edited, authorizationService);
        }

        return edited;
    }

    public static async Task RenameAsync(Role role, string name, AuthorizationService authorizationService, RootManager rootManager)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(authorizationService);
        ArgumentNullException.ThrowIfNull(rootManager);

        var newName = name.Trim();
        Authorization authorization;
        lock (EditLock)
        {
            (authorization, var oldName, var roles) = GetHolder(role);
            if (string.Equals(oldName, newName, StringComparison.Ordinal))
            {
                return;
            }

            ThrowIfInvalid(newName, roles);

            // A new role, as the registry keeps the key a role was attached under while the role stays in the dictionary.
            var renamed = new Role { Includes = role.Includes, Allow = role.Allow, Deny = role.Deny };
            authorization.Roles = ReplaceRole(roles, role, newName, renamed, authorizationService);
        }

        await PersistAsync(authorization, rootManager, $"The role was renamed to '{newName}'");
    }

    public static async Task DeleteAsync(Role role, RootManager rootManager)
    {
        ArgumentNullException.ThrowIfNull(rootManager);

        Authorization authorization;
        string name;
        lock (EditLock)
        {
            (authorization, name, var roles) = GetHolder(role);
            var remaining = new Dictionary<string, Role>(roles, StringComparer.Ordinal);
            remaining.Remove(name);
            authorization.Roles = remaining;
        }

        await PersistAsync(authorization, rootManager, $"The role '{name}' was deleted");
    }

    private static void ThrowIfInvalid(string name, IReadOnlyDictionary<string, Role>? roles)
    {
        if (name.Length == 0)
        {
            throw new InvalidOperationException("Enter a name.");
        }

        if (AuthorizationService.GetRoleNameError(name) is { } error)
        {
            throw new InvalidOperationException(error);
        }

        if (roles?.ContainsKey(name) == true)
        {
            throw new InvalidOperationException("A role with this name exists already.");
        }
    }

    // A copy with the replacement at the position of the replaced role. Only the replacement and the roles it includes
    // must compile, so that a broken role elsewhere does not block the change.
    private static Dictionary<string, Role> ReplaceRole(
        IReadOnlyDictionary<string, Role> roles, Role replaced, string name, Role replacement, AuthorizationService authorizationService)
    {
        var copy = new Dictionary<string, Role>(roles.Count, StringComparer.Ordinal);
        foreach (var (key, role) in roles)
        {
            if (ReferenceEquals(role, replaced))
            {
                copy.Add(name, replacement);
            }
            else
            {
                copy.Add(key, role);
            }
        }

        return AuthorizationSnapshot.GetRoleError(name, copy, authorizationService.PathProvider) is { } error
            ? throw new InvalidOperationException(error)
            : copy;
    }

    // Read under the edit lock: every change of a role, a delete and a reload of the file take the role out of its
    // Authorization, and a change made through it would overwrite that one or bring the role back.
    private static (Authorization Authorization, string Name, IReadOnlyDictionary<string, Role> Roles) GetHolder(Role role)
    {
        var (authorization, name) = role.FindParent();
        if (authorization?.Roles is { } roles && name is not null &&
            roles.TryGetValue(name, out var heldRole) && ReferenceEquals(heldRole, role))
        {
            return (authorization, name, roles);
        }

        throw new InvalidOperationException(ChangedMessage);
    }

    // As an edit dialog persists its save: written through the configuration writer of the Authorization, then applied,
    // also when nothing was written. The owner is the Authorization, as a deleted role has no parents to find a writer by.
    private static async Task PersistAsync(Authorization authorization, RootManager rootManager, string change)
    {
        bool isWritten;
        try
        {
            isWritten = await rootManager.GetConfigurationWriter(authorization).WriteConfigurationAsync(authorization, CancellationToken.None);
        }
        catch (Exception exception)
        {
            throw new InvalidOperationException(
                $"{change}, but the configuration could not be saved ({exception.Message}) and will be lost on restart.", exception);
        }

        await authorization.ApplyConfigurationAsync(CancellationToken.None);
        if (!isWritten)
        {
            throw new InvalidOperationException($"{change}, but the configuration was not saved and will be lost on restart.");
        }
    }
}
