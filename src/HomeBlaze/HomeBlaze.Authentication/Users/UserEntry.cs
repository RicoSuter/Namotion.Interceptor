using System.Collections.ObjectModel;
using HomeBlaze.Authentication.Data;
using HomeBlaze.Authentication.Roles;
using HomeBlaze.Authorization;

namespace HomeBlaze.Authentication.Users;

/// <summary>
/// A user as the user store holds it in memory: what the projection shows, without secrets, and the security stamp that
/// the sessions of the user are checked against.
/// </summary>
internal sealed record UserEntry
{
    public required string Id { get; init; }

    public required string UserName { get; init; }

    public string? DisplayName { get; init; }

    public string? Email { get; init; }

    public required ReadOnlyCollection<string> Roles { get; init; }

    public DateTimeOffset? LockoutEnd { get; init; }

    /// <summary>Whether a session of the user may do nothing but set a password, see <see cref="ApplicationUser.MustChangePassword"/>.</summary>
    public bool MustChangePassword { get; init; }

    /// <summary>Whether the user signs in with an empty password, as the seeded administrator does until they set one.</summary>
    public bool AllowsEmptyPassword { get; init; }

    public DateTimeOffset? LastLogin { get; init; }

    public bool IsBuiltIn { get; init; }

    /// <summary>Whether the user is an administrator as stored, see <see cref="ApplicationUser.IsAdministrator"/>.</summary>
    public bool IsAdministrator { get; init; }

    /// <summary>The security stamp as stored; it must follow every change of the stored one, or the sessions of the user are refused.</summary>
    public string? SecurityStamp { get; init; }

    public bool IsLockedByAdministrator => ApplicationUser.IsAdministratorLockoutEnd(LockoutEnd);

    /// <summary>Whether the user is a person, not a built-in user, who is an administrator, locked or not.</summary>
    public bool IsPersonAdministrator => IsAdministrator && !IsBuiltIn;

    /// <summary>Whether <paramref name="user"/> is the built-in user <see cref="NameRules.McpUserName"/>.</summary>
    public static bool IsMcpUser(UserEntry user) =>
        user.IsBuiltIn && string.Equals(user.UserName, NameRules.McpUserName, StringComparison.Ordinal);

    /// <summary>Gets the user as stored in <paramref name="user"/>, holding <paramref name="roles"/>, which are normalized.</summary>
    public static UserEntry From(ApplicationUser user, ReadOnlyCollection<string> roles) => new()
    {
        Id = user.Id,
        UserName = user.UserName!,
        DisplayName = user.DisplayName,
        Email = user.Email,
        Roles = roles,
        LockoutEnd = user.LockoutEnd,
        MustChangePassword = user.MustChangePassword,
        AllowsEmptyPassword = user.AllowsEmptyPassword,
        LastLogin = user.LastLogin,
        IsBuiltIn = user.IsBuiltIn,
        IsAdministrator = user.IsAdministrator,
        SecurityStamp = user.SecurityStamp
    };

    public PersonRoleSet ToPersonRoleSet() => new(Roles, IsLockedByAdministrator);

    public UserSnapshot ToSnapshot(DateTimeOffset now, bool hasKey) =>
        new(UserName, Email, Roles, IsLockedByAdministrator, GetSignInLockedOutUntil(now), MustChangePassword, LastLogin, IsBuiltIn, hasKey, DisplayName, IsPersonAdministrator);

    private DateTimeOffset? GetSignInLockedOutUntil(DateTimeOffset now) =>
        !IsLockedByAdministrator && LockoutEnd > now ? LockoutEnd : null;
}
