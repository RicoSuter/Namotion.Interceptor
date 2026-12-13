using System.Collections.ObjectModel;
using HomeBlaze.Authentication.Roles;
using HomeBlaze.Authorization;

namespace HomeBlaze.Authentication.Users;

/// <summary>
/// The users of the user store, indexed by id and by name, and the stored hash of the key of the built-in user
/// <see cref="NameRules.McpUserName"/>; never changed once built.
/// </summary>
internal sealed class UserState
{
    public static readonly UserState Empty = new([], null);

    public UserState(List<UserEntry> users, string? mcpKeyHash)
    {
        McpKeyHash = mcpKeyHash;
        ById = users.ToDictionary(user => user.Id, StringComparer.Ordinal);
        ByName = users.ToDictionary(user => user.UserName, StringComparer.Ordinal);
        RoleSets = [.. users.Select(user => new PrincipalRoleSet(user.UserName, user.Roles))];
        PersonRoleSets = [.. users.Where(user => !user.IsBuiltIn).Select(user => user.ToPersonRoleSet())];
    }

    public Dictionary<string, UserEntry> ById { get; }

    public Dictionary<string, UserEntry> ByName { get; }

    public PrincipalRoleSet[] RoleSets { get; }

    /// <summary>The role names of every user who is a person, not a built-in user, and whether an administrator locked them.</summary>
    public PersonRoleSet[] PersonRoleSets { get; }

    /// <summary>Whether the seeded administrator <see cref="AdminSeeding.AdminUserName"/> signs in with an empty password.</summary>
    public bool IsSeededAdministratorUnclaimed =>
        ByName.TryGetValue(AdminSeeding.AdminUserName, out var admin) && admin.AllowsEmptyPassword;

    /// <summary>
    /// Whether a person other than the user with <paramref name="exceptUserId"/> is an administrator; one an administrator
    /// locked counts only with <paramref name="includeLocked"/>.
    /// </summary>
    public bool HasOtherAdministrator(string exceptUserId, bool includeLocked) =>
        ById.Values.Any(user => user.Id != exceptUserId && user.IsPersonAdministrator && (includeLocked || !user.IsLockedByAdministrator));

    /// <summary>The stored hash of the key of the built-in user <see cref="NameRules.McpUserName"/>, or null when it has none.</summary>
    public string? McpKeyHash { get; }

    /// <summary>Gets a state with <paramref name="user"/> added, or in place of the user with its id.</summary>
    public UserState With(UserEntry user) =>
        new([.. ById.Values.Where(existing => existing.Id != user.Id), user], McpKeyHash);

    /// <summary>Gets a state without the user with <paramref name="userId"/>.</summary>
    public UserState Without(string userId) =>
        new([.. ById.Values.Where(existing => existing.Id != userId)], McpKeyHash);

    /// <summary>Gets a state in which the users holding the role <paramref name="oldName"/> hold <paramref name="newName"/> instead.</summary>
    public UserState WithRoleRenamed(string oldName, string newName) =>
        new([.. ById.Values.Select(user => user.Roles.Contains(oldName, StringComparer.Ordinal)
            ? user with { Roles = Rename(user.Roles, oldName, newName) }
            : user)], McpKeyHash);

    /// <summary>Gets a state with <paramref name="mcpKeyHash"/> as the stored hash of the key of the built-in user <see cref="NameRules.McpUserName"/>.</summary>
    public UserState WithMcpKeyHash(string? mcpKeyHash) => new([.. ById.Values], mcpKeyHash);

    private static ReadOnlyCollection<string> Rename(IEnumerable<string> roles, string oldName, string newName) =>
        Array.AsReadOnly(roles
            .Select(role => string.Equals(role, oldName, StringComparison.Ordinal) ? newName : role)
            .Order(StringComparer.Ordinal)
            .ToArray());
}
