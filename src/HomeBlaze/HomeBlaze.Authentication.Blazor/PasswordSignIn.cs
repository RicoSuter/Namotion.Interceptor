using System.Security.Claims;
using HomeBlaze.Authentication.Data;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;

namespace HomeBlaze.Authentication.Blazor;

/// <summary>How a <see cref="PasswordSignIn"/> ended.</summary>
internal enum PasswordSignInOutcome
{
    /// <summary>The person is signed in.</summary>
    SignedIn,

    /// <summary>The person is signed in, but may do nothing but set a password until they set one.</summary>
    SignedInToSetPassword,

    /// <summary>The attempt is refused, see <see cref="SignInRefusals.Message"/>.</summary>
    Refused,

    /// <summary>The password is right, but it is an initial password that expired, see <see cref="PasswordSignIn.InitialPasswordExpiredMessage"/>.</summary>
    InitialPasswordExpired
}

/// <summary>
/// Signs a person in with their user name and password, or the seeded or reset administrator with the empty password
/// until they set one. Every refusal looks the same, see <see cref="SignInRefusals"/>, but that of a right initial password
/// that expired. Scoped per request.
/// </summary>
internal sealed class PasswordSignIn(
    UserManager<ApplicationUser> userManager,
    SignInManager<ApplicationUser> signInManager,
    IPasswordHasher<ApplicationUser> passwordHasher,
    UserStore userStore,
    TimeProvider timeProvider,
    ILogger<PasswordSignIn> logger)
{
    /// <summary>The message of a right initial password that expired.</summary>
    public const string InitialPasswordExpiredMessage = "This initial password has expired. Ask an administrator to reset your password.";

    // The authentication method Identity's PasswordSignInAsync records.
    private static readonly Claim[] PasswordMethodClaims = [new("amr", "pwd")];

    /// <summary>
    /// Signs in the user named <paramref name="userName"/> with <paramref name="password"/> from the request
    /// <paramref name="context"/>, with a session that outlives the browser when <paramref name="isPersistent"/>, never
    /// for a person who must set a password first, and returns the outcome.
    /// </summary>
    // Every refusal verifies one password hash, a stored or a dummy one, so that the hash work is the same whether or not
    // the user exists, has a password or is locked out. Only that work is equal: a wrong password for an existing user
    // also stores the failed access, which an unknown name does not.
    public async Task<PasswordSignInOutcome> SignInAsync(HttpContext context, string userName, string password, bool isPersistent)
    {
        var user = await SignInRefusals.FindUserAsync(userManager, userName);
        if (user is null || user.IsBuiltIn)
        {
            SignInRefusals.VerifyDummyPassword(passwordHasher, password);
            await RefuseAsync(context, user, wasLockedOut: false);
            return PasswordSignInOutcome.Refused;
        }

        var wasLockedOut = await userManager.IsLockedOutAsync(user);
        if (password.Length == 0)
        {
            return await SignInWithEmptyPasswordAsync(context, user, wasLockedOut);
        }

        // Identity verifies no hash for a user without a password or locked out.
        if (user.PasswordHash is null || wasLockedOut)
        {
            SignInRefusals.VerifyDummyPassword(passwordHasher, password);
        }

        var result = await signInManager.CheckPasswordSignInAsync(user, password, lockoutOnFailure: true);
        if (!result.Succeeded)
        {
            await RefuseAsync(context, user, wasLockedOut);
            return PasswordSignInOutcome.Refused;
        }

        return await SignInWithVerifiedPasswordAsync(context, user, isPersistent);
    }

    private async Task<PasswordSignInOutcome> SignInWithVerifiedPasswordAsync(HttpContext context, ApplicationUser user, bool isPersistent)
    {
        // Only after the password is verified, so that the message reveals nothing to someone who does not know it. The
        // right password counts as no failed access.
        if (user.IsInitialPasswordExpired(timeProvider.GetUtcNow()))
        {
            AuthenticationEvents.SignInFailed(logger, user.UserName ?? user.Id, SignInRefusals.GetRemoteAddress(context));
            return PasswordSignInOutcome.InitialPasswordExpired;
        }

        // A person who must set a password gets a session that ends with the browser, as with the empty password.
        var mustChangePassword = user.MustChangePassword;
        await signInManager.SignInWithClaimsAsync(user, isPersistent && !mustChangePassword, PasswordMethodClaims);
        await SignedInAsync(context, user);
        return mustChangePassword ? PasswordSignInOutcome.SignedInToSetPassword : PasswordSignInOutcome.SignedIn;
    }

    // Only the seeded or reset administrator, until they set a password. The store confines the session to setting it, see
    // UserStore.RequiresPasswordChange.
    private async Task<PasswordSignInOutcome> SignInWithEmptyPasswordAsync(HttpContext context, ApplicationUser user, bool wasLockedOut)
    {
        if (!user.AllowsEmptyPassword || user.PasswordHash is not null || wasLockedOut)
        {
            SignInRefusals.VerifyDummyPassword(passwordHasher, string.Empty);
            await RefuseAsync(context, user, wasLockedOut);
            return PasswordSignInOutcome.Refused;
        }

        await signInManager.SignInAsync(user, isPersistent: false);
        await SignedInAsync(context, user);
        return PasswordSignInOutcome.SignedInToSetPassword;
    }

    private async Task SignedInAsync(HttpContext context, ApplicationUser user)
    {
        await userStore.RecordSignInAsync(user.Id, CancellationToken.None);
        AuthenticationEvents.SignInSucceeded(logger, user.UserName ?? user.Id, SignInRefusals.GetRemoteAddress(context));
    }

    private Task RefuseAsync(HttpContext context, ApplicationUser? user, bool wasLockedOut) =>
        SignInRefusals.LogAsync(logger, userManager, userStore, context, user, wasLockedOut);
}
