using System.ComponentModel;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Security;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry.Attributes;

namespace HomeBlaze.Authorization;

/// <summary>
/// A user of the installation, shown from the authentication database. Its members change only through the user
/// store; its name is its key in the users of the authorization.
/// </summary>
[Description("A person who signs in, or a built-in principal")]
[DisplayName("User")]
[SubjectIcon("Person")]
[ExcludeFromCreation]
[InterceptorSubject]
public partial class User : ITitleProvider, IHiddenFromConnectors
{
    /// <summary>The name the user signs in with.</summary>
    [State]
    public partial string UserName { get; internal set; }

    /// <summary>The name shown for the user in place of <see cref="UserName"/>, or null.</summary>
    [State]
    public partial string? DisplayName { get; internal set; }

    /// <summary>The email address, or null.</summary>
    [State]
    public partial string? Email { get; internal set; }

    /// <summary>The names of the roles assigned to the user.</summary>
    [State]
    public partial IReadOnlyList<string> Roles { get; internal set; }

    /// <summary>Whether the user is an administrator, the setting "Administrator"; built-in users never are.</summary>
    [State("Administrator")]
    public partial bool IsAdministrator { get; internal set; }

    /// <summary>Whether an administrator locked the user, who then cannot sign in until unlocked.</summary>
    [State("Locked")]
    public partial bool IsLocked { get; internal set; }

    /// <summary>
    /// Until when signing in is blocked after wrong passwords, as of the last change of the users, or null when it was not
    /// blocked then or an administrator locked the user. A time in the past means signing in is no longer blocked.
    /// </summary>
    [State("Signing in blocked until")]
    public partial DateTimeOffset? SignInLockedOutUntil { get; internal set; }

    /// <summary>Whether the user must set a password before anything else.</summary>
    [State]
    public partial bool MustChangePassword { get; internal set; }

    /// <summary>The time of the last successful sign-in, or null.</summary>
    [State]
    public partial DateTimeOffset? LastLogin { get; internal set; }

    /// <summary>Whether this is a built-in user, which cannot sign in, be removed, locked or reset.</summary>
    [State]
    public partial bool IsBuiltIn { get; internal set; }

    /// <summary>
    /// Whether the user has the key that clients of the external MCP endpoint must present, which is closed without one;
    /// only the built-in user <see cref="NameRules.McpUserName"/> can have it, so it is false for every other user.
    /// </summary>
    [State]
    public partial bool HasKey { get; internal set; }

    /// <summary>
    /// What makes the user a risk, or null: the built-in user <see cref="NameRules.AnonymousUserName"/> holding roles,
    /// which apply to everyone who can reach the user interface.
    /// </summary>
    [State]
    public partial string? Warning { get; internal set; }

    /// <summary>
    /// The display name followed by the user name in parentheses, so that users with the same display name can be told
    /// apart, or the user name when there is no display name.
    /// </summary>
    public string Title => DisplayName is { } displayName ? $"{displayName} ({UserName})" : UserName;

    private const string BuiltInUserReason = "Built-in users cannot be removed, reset, locked or unlocked.";
    private const string BuiltInDisplayNameReason = "Built-in users have no display name.";
    private const string BuiltInAdministratorReason = "Built-in users cannot be administrators.";
    private static readonly string KeyReason = $"Only the built-in user {NameRules.McpUserName} has a key.";

    /// <summary>Whether <see cref="RemoveAsync"/> applies: not for a built-in user, which the user store refuses.</summary>
    [Derived]
    [PropertyAttribute("Remove", KnownAttributes.IsEnabled)]
    public bool IsRemoveEnabled => !IsBuiltIn;

    /// <summary>Why <see cref="RemoveAsync"/> does not apply, or null.</summary>
    [Derived]
    [PropertyAttribute("Remove", KnownAttributes.DisabledReason)]
    public string? RemoveDisabledReason => IsBuiltIn ? BuiltInUserReason : null;

    /// <summary>Whether <see cref="ResetPasswordAsync"/> applies: not for a built-in user, which has no password.</summary>
    [Derived]
    [PropertyAttribute("ResetPassword", KnownAttributes.IsEnabled)]
    public bool IsResetPasswordEnabled => !IsBuiltIn;

    /// <summary>Why <see cref="ResetPasswordAsync"/> does not apply, or null.</summary>
    [Derived]
    [PropertyAttribute("ResetPassword", KnownAttributes.DisabledReason)]
    public string? ResetPasswordDisabledReason => IsBuiltIn ? BuiltInUserReason : null;

    /// <summary>Whether <see cref="LockAsync"/> applies: not for a built-in user, which cannot sign in.</summary>
    [Derived]
    [PropertyAttribute("Lock", KnownAttributes.IsEnabled)]
    public bool IsLockEnabled => !IsBuiltIn;

    /// <summary>Why <see cref="LockAsync"/> does not apply, or null.</summary>
    [Derived]
    [PropertyAttribute("Lock", KnownAttributes.DisabledReason)]
    public string? LockDisabledReason => IsBuiltIn ? BuiltInUserReason : null;

    /// <summary>Whether <see cref="UnlockAsync"/> applies: not for a built-in user, which cannot sign in.</summary>
    [Derived]
    [PropertyAttribute("Unlock", KnownAttributes.IsEnabled)]
    public bool IsUnlockEnabled => !IsBuiltIn;

    /// <summary>Why <see cref="UnlockAsync"/> does not apply, or null.</summary>
    [Derived]
    [PropertyAttribute("Unlock", KnownAttributes.DisabledReason)]
    public string? UnlockDisabledReason => IsBuiltIn ? BuiltInUserReason : null;

    /// <summary>Whether <see cref="SetDisplayNameAsync"/> applies: not for a built-in user, which has no display name.</summary>
    [Derived]
    [PropertyAttribute("SetDisplayName", KnownAttributes.IsEnabled)]
    public bool IsSetDisplayNameEnabled => !IsBuiltIn;

    /// <summary>Why <see cref="SetDisplayNameAsync"/> does not apply, or null.</summary>
    [Derived]
    [PropertyAttribute("SetDisplayName", KnownAttributes.DisabledReason)]
    public string? SetDisplayNameDisabledReason => IsBuiltIn ? BuiltInDisplayNameReason : null;

    /// <summary>Whether <see cref="SetAdministratorAsync"/> applies: not for a built-in user, which cannot be an administrator.</summary>
    [Derived]
    [PropertyAttribute("SetAdministrator", KnownAttributes.IsEnabled)]
    public bool IsSetAdministratorEnabled => !IsBuiltIn;

    /// <summary>Why <see cref="SetAdministratorAsync"/> does not apply, or null.</summary>
    [Derived]
    [PropertyAttribute("SetAdministrator", KnownAttributes.DisabledReason)]
    public string? SetAdministratorDisabledReason => IsBuiltIn ? BuiltInAdministratorReason : null;

    /// <summary>Whether <see cref="CreateKeyAsync"/> applies: only for the built-in user <see cref="NameRules.McpUserName"/>.</summary>
    [Derived]
    [PropertyAttribute("CreateKey", KnownAttributes.IsEnabled)]
    public bool IsCreateKeyEnabled => IsMcpUser;

    /// <summary>Why <see cref="CreateKeyAsync"/> does not apply, or null.</summary>
    [Derived]
    [PropertyAttribute("CreateKey", KnownAttributes.DisabledReason)]
    public string? CreateKeyDisabledReason => IsMcpUser ? null : KeyReason;

    /// <summary>Whether <see cref="RevokeKeyAsync"/> applies: only for the built-in user <see cref="NameRules.McpUserName"/>.</summary>
    [Derived]
    [PropertyAttribute("RevokeKey", KnownAttributes.IsEnabled)]
    public bool IsRevokeKeyEnabled => IsMcpUser;

    /// <summary>Why <see cref="RevokeKeyAsync"/> does not apply, or null.</summary>
    [Derived]
    [PropertyAttribute("RevokeKey", KnownAttributes.DisabledReason)]
    public string? RevokeKeyDisabledReason => IsMcpUser ? null : KeyReason;

    private bool IsMcpUser => IsBuiltIn && string.Equals(UserName, NameRules.McpUserName, StringComparison.Ordinal);

    public User()
    {
        UserName = string.Empty;
        DisplayName = null;
        Email = null;
        Roles = [];
        IsAdministrator = false;
        IsLocked = false;
        SignInLockedOutUntil = null;
        MustChangePassword = false;
        LastLogin = null;
        IsBuiltIn = false;
        HasKey = false;
        Warning = null;
    }

    internal static User Create(UserSnapshot user)
    {
        var created = new User();
        created.Update(user);
        return created;
    }

    /// <summary>Takes the values of <paramref name="user"/>.</summary>
    internal void Update(UserSnapshot user)
    {
        UserName = user.UserName;
        DisplayName = user.DisplayName;
        Email = user.Email;
        if (!Roles.SequenceEqual(user.Roles, StringComparer.Ordinal))
        {
            Roles = [.. user.Roles];
        }

        IsAdministrator = user.IsAdministrator;
        IsLocked = user.IsLocked;
        SignInLockedOutUntil = user.SignInLockedOutUntil;
        MustChangePassword = user.MustChangePassword;
        LastLogin = user.LastLogin;
        IsBuiltIn = user.IsBuiltIn;
        HasKey = user.HasKey;
        Warning = GetWarning(user);
    }

    private static string? GetWarning(UserSnapshot user) =>
        user.IsBuiltIn && user.Roles.Count > 0 && string.Equals(user.UserName, NameRules.AnonymousUserName, StringComparison.Ordinal)
            ? $"{NameRules.AnonymousUserName} holds {string.Join(", ", user.Roles)}: everyone who can reach the user interface gets these roles without signing in. Give {NameRules.AnonymousUserName} roles only on a trusted network."
            : null;

    /// <summary>Removes the user.</summary>
    [Operation(Title = "Remove", Description = "Deletes the user and ends their sessions.", Icon = "Delete", RequiresAdministration = true, RequiresConfirmation = true)]
    public async Task RemoveAsync([FromServices] IUserAdministration administration, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(administration);

        ThrowIfRefused(await administration.RemoveAsync(UserName, cancellationToken));
    }

    /// <summary>Replaces the password with an initial password, ends the user's sessions and returns the initial password.</summary>
    [Operation(Title = "Reset Password", Description = "Replaces the password of the user with an initial password, shown next, and ends their sessions; they sign in with it once to choose a new one.", Icon = "LockReset", RequiresAdministration = true, RequiresConfirmation = true)]
    public async Task<OneTimeSecret> ResetPasswordAsync([FromServices] IUserAdministration administration, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(administration);

        var result = await administration.ResetPasswordAsync(UserName, cancellationToken);
        ThrowIfRefused(result);
        return Authorization.CreateInitialPasswordSecret(UserName, result.InitialPassword!);
    }

    /// <summary>Locks the user until unlocked and ends their sessions.</summary>
    [Operation(Title = "Lock", Icon = "Lock", RequiresAdministration = true)]
    public async Task LockAsync([FromServices] IUserAdministration administration, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(administration);

        ThrowIfRefused(await administration.SetLockedAsync(UserName, true, cancellationToken));
    }

    /// <summary>Unlocks the user, also from a lockout after wrong passwords.</summary>
    [Operation(Title = "Unlock", Icon = "LockOpen", RequiresAdministration = true)]
    public async Task UnlockAsync([FromServices] IUserAdministration administration, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(administration);

        ThrowIfRefused(await administration.SetLockedAsync(UserName, false, cancellationToken));
    }

    /// <summary>Replaces the roles of the user; their open sessions keep going with the new roles.</summary>
    [Operation(Title = "Set Roles", Description = "Replaces the roles of the user.", Icon = "Badge", RequiresAdministration = true)]
    public async Task SetRolesAsync(
        [FromServices] IUserAdministration administration,
        [OperationParameter(Editor = AuthorizationParameterEditors.RoleNames, InitialValueProperty = nameof(Roles))] string[] roles,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(administration);
        ArgumentNullException.ThrowIfNull(roles);

        ThrowIfRefused(await administration.SetRolesAsync(UserName, roles, cancellationToken));
    }

    /// <summary>Sets the name shown for the user in place of their user name; an empty one removes it. Their sessions keep going.</summary>
    [Operation(Title = "Set Display Name", Description = "Sets the name shown for the user in place of their user name, such as their full name. An empty name removes it.", Icon = "DriveFileRenameOutline", RequiresAdministration = true)]
    public async Task SetDisplayNameAsync(
        [FromServices] IUserAdministration administration,
        [OperationParameter(InitialValueProperty = nameof(DisplayName))] string? displayName,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(administration);

        ThrowIfRefused(await administration.SetDisplayNameAsync(UserName, displayName, cancellationToken));
    }

    /// <summary>Makes the user an administrator, or no longer one; their open sessions keep going.</summary>
    [Operation(Title = "Set Administrator", Description = "Sets whether the user is an administrator. The last unlocked administrator stays one.", Icon = "AdminPanelSettings", RequiresAdministration = true)]
    public async Task SetAdministratorAsync(
        [FromServices] IUserAdministration administration,
        [OperationParameter(InitialValueProperty = nameof(IsAdministrator))] bool isAdministrator,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(administration);

        ThrowIfRefused(await administration.SetAdministratorAsync(UserName, isAdministrator, cancellationToken));
    }

    /// <summary>
    /// Creates the key that clients of the external MCP endpoint must present, replacing an earlier one, and returns it
    /// once. Only for the built-in user <see cref="NameRules.McpUserName"/>.
    /// </summary>
    [Operation(Title = "Create Key", Description = "Opens the external MCP endpoint to clients that present the key, which is shown next, once. A new key replaces the current one, which clients then can no longer use.", Icon = "Key", RequiresAdministration = true, RequiresConfirmation = true)]
    public async Task<OneTimeSecret> CreateKeyAsync([FromServices] IUserAdministration administration, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(administration);

        ThrowIfNotMcpUser();
        var result = await administration.CreateMcpKeyAsync(cancellationToken);
        ThrowIfRefused(result);
        return new OneTimeSecret(
            $"Key of {NameRules.McpUserName}",
            "Clients of the external MCP endpoint must present this key as a bearer token. It is shown only now; creating a key again replaces it.",
            result.McpKey!);
    }

    /// <summary>
    /// Removes the key, which closes the external MCP endpoint until a key is created again. Only for the built-in user
    /// <see cref="NameRules.McpUserName"/>.
    /// </summary>
    [Operation(Title = "Revoke Key", Description = "Closes the external MCP endpoint: every client is refused until a key is created again.", Icon = "KeyOff", RequiresAdministration = true, RequiresConfirmation = true)]
    public async Task RevokeKeyAsync([FromServices] IUserAdministration administration, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(administration);

        ThrowIfNotMcpUser();
        ThrowIfRefused(await administration.RevokeMcpKeyAsync(cancellationToken));
    }

    internal static void ThrowIfRefused(UserChangeResult result)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(result.Error);
        }
    }

    private void ThrowIfNotMcpUser()
    {
        if (!IsMcpUser)
        {
            throw new InvalidOperationException($"Only the built-in user '{NameRules.McpUserName}' has a key.");
        }
    }
}
