using HomeBlaze.Authentication.Data;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;

namespace HomeBlaze.Authentication.Blazor;

/// <summary>How a <see cref="PasswordChange"/> ended.</summary>
internal enum PasswordChangeOutcome
{
    /// <summary>The password is stored, and the session is signed in again with the new security stamp.</summary>
    Changed,

    /// <summary>The password is not stored; the errors say why.</summary>
    Refused,

    /// <summary>The session was ended, or ended now: it is signed out and nothing is stored.</summary>
    SignedOut
}

/// <summary>
/// Sets the password of the signed-in person who must change it, or changes it with their current password, and ends
/// their other sessions. Scoped per request.
/// </summary>
internal sealed class PasswordChange(
    AuthenticationDbContext database,
    UserManager<ApplicationUser> userManager,
    SignInManager<ApplicationUser> signInManager,
    UserStore userStore,
    TimeProvider timeProvider,
    ILogger<PasswordChange> logger)
{
    /// <summary>The error of new passwords that differ.</summary>
    public const string MismatchError = "The new passwords do not match.";

    /// <summary>The error while the person is locked out after failed attempts with their password.</summary>
    public const string LockedOutError = "Too many wrong passwords. Try again in a few minutes.";

    /// <summary>The error of a new password that is the initial password.</summary>
    public const string InitialPasswordReusedError = "Choose a password other than the initial password.";

    /// <summary>
    /// Stores <paramref name="newPassword"/> for the person of <paramref name="context"/>, verifying
    /// <paramref name="currentPassword"/> unless they must change their password, and returns the outcome and the errors
    /// of a refusal.
    /// </summary>
    public async Task<(PasswordChangeOutcome Outcome, IReadOnlyList<string> Errors)> ChangeAsync(
        HttpContext context, string currentPassword, string newPassword, string confirmPassword)
    {
        // The session check of the request reads the store, which a change made another way, such as a restored database,
        // may not have reached yet, so the stamp and the lock are checked against the database before anything is stored.
        var user = await signInManager.ValidateSecurityStampAsync(context.User);
        if (user is null || user.IsLockedByAdministrator())
        {
            return await SignOutAsync();
        }

        // A person who must change their password signed in with the initial or the empty password in this session, as a
        // reset ends every session, so they are not asked for it again.
        var requiresCurrentPassword = user.PasswordHash is not null && !user.MustChangePassword;
        if (await GetRefusalAsync(user, requiresCurrentPassword, newPassword, confirmPassword) is { } refusal)
        {
            return (PasswordChangeOutcome.Refused, [refusal]);
        }

        var result = await StorePasswordAsync(database, userManager, user, requiresCurrentPassword, currentPassword, newPassword);
        if (!result.Succeeded)
        {
            return await RefuseAsync(user, result);
        }

        // The store first, so that it holds the new stamp before the cookie that carries it is issued. The password is
        // committed, so a failure here fails no request: the store refuses the new cookie until it reloads the user, which
        // the first request with that cookie starts, see UserStore.RequestStampReload.
        try
        {
            await userStore.RefreshUserAsync(user.Id, CancellationToken.None);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "The password of user {UserId} was stored, but the user could not be reloaded.", user.Id);
        }

        await signInManager.RefreshSignInAsync(user);
        AuthenticationEvents.PasswordChanged(logger, user.UserName ?? user.Id);
        return (PasswordChangeOutcome.Changed, []);
    }

    // Why the password cannot be set before anything is stored, or null.
    private async Task<string?> GetRefusalAsync(ApplicationUser user, bool requiresCurrentPassword, string newPassword, string confirmPassword)
    {
        if (!requiresCurrentPassword && user.IsInitialPasswordExpired(timeProvider.GetUtcNow()))
        {
            return PasswordSignIn.InitialPasswordExpiredMessage;
        }

        // A lockout ends no session, so another session of the user could keep guessing the current password; it is
        // refused without signing the session out, as anyone can start the lockout by failing to sign in as the user.
        // Without a current password to enter there is nothing to guess, so a required password can still be set.
        if (requiresCurrentPassword && await userManager.IsLockedOutAsync(user))
        {
            return LockedOutError;
        }

        if (!string.Equals(newPassword, confirmPassword, StringComparison.Ordinal))
        {
            return MismatchError;
        }

        if (!requiresCurrentPassword && user.PasswordHash is not null &&
            userManager.PasswordHasher.VerifyHashedPassword(user, user.PasswordHash, newPassword) != PasswordVerificationResult.Failed)
        {
            return InitialPasswordReusedError;
        }

        return null;
    }

    // Several saves, so in one transaction: a password stored without the stamp would be refused to the person and end
    // their session at the next stamp check.
    private static async Task<IdentityResult> StorePasswordAsync(
        AuthenticationDbContext database, UserManager<ApplicationUser> userManager, ApplicationUser user, bool requiresCurrentPassword,
        string currentPassword, string newPassword)
    {
        await using var transaction = await database.Database.BeginTransactionAsync();
        IdentityResult result;
        if (requiresCurrentPassword)
        {
            result = await userManager.ChangePasswordAsync(user, currentPassword, newPassword);
        }
        else
        {
            result = await userManager.RemovePasswordAsync(user);
            if (result.Succeeded)
            {
                result = await userManager.AddPasswordAsync(user, newPassword);
            }
        }

        if (result.Succeeded)
        {
            user.ClearRequiredPasswordChange();
            // Also stores the cleared state, and ends the other sessions of the user.
            result = await userManager.UpdateSecurityStampAsync(user);
        }

        if (result.Succeeded)
        {
            await transaction.CommitAsync();
            return result;
        }

        await transaction.RollbackAsync();
        // The failed steps changed the user in memory, such as its stamp, which a session signed in with it would carry.
        await database.Entry(user).ReloadAsync();
        return result;
    }

    // A wrong current password counts as a failed sign-in. The lockout it starts is refused as one found before the
    // attempt, without signing out, as the failed sign-ins of anyone else may have counted towards it.
    private async Task<(PasswordChangeOutcome Outcome, IReadOnlyList<string> Errors)> RefuseAsync(ApplicationUser user, IdentityResult result)
    {
        IReadOnlyList<string> errors = [.. result.Errors.Select(error => error.Description)];
        if (!result.Errors.Any(error => error.Code == nameof(IdentityErrorDescriber.PasswordMismatch)))
        {
            return (PasswordChangeOutcome.Refused, errors);
        }

        var counted = await userManager.AccessFailedAsync(user);
        if (!counted.Succeeded)
        {
            logger.LogWarning(
                "Could not {Step} of user {UserId}: {Errors}", "count the failed access", user.Id, string.Join(", ", counted.Errors.Select(error => error.Code)));
        }

        if (await userManager.IsLockedOutAsync(user))
        {
            await PasswordSignIn.LogLockoutAsync(logger, userStore, user);
            return (PasswordChangeOutcome.Refused, [LockedOutError]);
        }

        return (PasswordChangeOutcome.Refused, errors);
    }

    private async Task<(PasswordChangeOutcome Outcome, IReadOnlyList<string> Errors)> SignOutAsync()
    {
        await signInManager.SignOutAsync();
        return (PasswordChangeOutcome.SignedOut, []);
    }
}
