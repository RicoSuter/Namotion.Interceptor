using System.ComponentModel.DataAnnotations;
using HomeBlaze.Authorization;
using Microsoft.AspNetCore.Identity;

namespace HomeBlaze.Authentication.Data;

/// <summary>A user of the authentication database.</summary>
public class ApplicationUser : IdentityUser
{
    /// <summary>The end of the lockout that an administrator sets, which lasts until they unlock the user.</summary>
    public static readonly DateTimeOffset AdministratorLockoutEnd = DateTimeOffset.MaxValue;

    /// <summary>The name shown for the user in place of their user name, or null, see <see cref="NameRules.GetDisplayNameError"/>.</summary>
    [MaxLength(NameRules.MaximumDisplayNameLength)]
    public string? DisplayName { get; set; }

    /// <summary>
    /// Whether the user may sign in with an empty password: only the seeded administrator, until a password is set.
    /// </summary>
    public bool AllowsEmptyPassword { get; set; }

    /// <summary>
    /// Whether the user is an administrator, the setting "Administrator"; it only counts for a person, never for a built-in
    /// user.
    /// </summary>
    public bool IsAdministrator { get; set; }

    /// <summary>Whether this is a built-in user (<c>anonymous</c>, <c>mcp</c>), which cannot sign in, be removed, locked or reset.</summary>
    public bool IsBuiltIn { get; set; }

    /// <summary>
    /// When the initial password that adding or resetting the user gave them expires, or null once they set their own
    /// password.
    /// </summary>
    public DateTimeOffset? InitialPasswordExpiry { get; set; }

    /// <summary>
    /// Whether the user may do nothing but set a password until they set one: they hold an initial password or may sign in
    /// with an empty one.
    /// </summary>
    public bool MustChangePassword => InitialPasswordExpiry is not null || AllowsEmptyPassword;

    /// <summary>The time of the last successful sign-in.</summary>
    public DateTimeOffset? LastLogin { get; set; }

    /// <summary>Whether an administrator locked the user, unlike a lockout after failed sign-ins, which ends by itself.</summary>
    public bool IsLockedByAdministrator() => IsAdministratorLockoutEnd(LockoutEnd);

    /// <summary>Whether the user holds an initial password that expired before <paramref name="now"/>.</summary>
    public bool IsInitialPasswordExpired(DateTimeOffset now) => now > InitialPasswordExpiry;

    /// <summary>Records that the user set their own password, which ends <see cref="MustChangePassword"/>; does not store the user.</summary>
    public void ClearRequiredPasswordChange()
    {
        InitialPasswordExpiry = null;
        AllowsEmptyPassword = false;
    }

    /// <summary>Whether <paramref name="lockoutEnd"/> is <see cref="AdministratorLockoutEnd"/>.</summary>
    internal static bool IsAdministratorLockoutEnd(DateTimeOffset? lockoutEnd) => lockoutEnd == AdministratorLockoutEnd;
}
