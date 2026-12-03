using System.Security.Claims;
using System.Text;
using HomeBlaze.Authentication.Data;
using HomeBlaze.Authorization;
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

    /// <summary>The attempt is refused, see <see cref="PasswordSignIn.RefusalMessage"/>.</summary>
    Refused,

    /// <summary>The password is right, but it is an initial password that expired, see <see cref="PasswordSignIn.InitialPasswordExpiredMessage"/>.</summary>
    InitialPasswordExpired
}

/// <summary>
/// Signs a person in with their user name and password, or the seeded or reset administrator with the empty password
/// until they set one. Every refusal gives <see cref="RefusalMessage"/> and takes the same work whether or not the user
/// exists, but that of a right initial password that expired. Scoped per request.
/// </summary>
internal sealed class PasswordSignIn(
    UserManager<ApplicationUser> userManager,
    SignInManager<ApplicationUser> signInManager,
    IPasswordHasher<ApplicationUser> passwordHasher,
    UserStore userStore,
    TimeProvider timeProvider,
    ILogger<PasswordSignIn> logger)
{
    /// <summary>The one message of every refused sign-in, so that it reveals neither whether a user exists nor whether they are locked out.</summary>
    public const string RefusalMessage = "The user name or password is wrong, or the account is locked. Try again later.";

    /// <summary>The message of a right initial password that expired.</summary>
    public const string InitialPasswordExpiredMessage = "This initial password has expired. Ask an administrator to reset your password.";

    // Logged in place of a typed name that matches no user, which may be a password typed into the wrong field.
    private const string UnknownUserName = "(unknown user)";

    private static readonly ApplicationUser DummyUser = new();

    // The authentication method Identity's PasswordSignInAsync records.
    private static readonly Claim[] PasswordMethodClaims = [new("amr", "pwd")];

    // Created once with the hasher of the first refusal; a benign race creates it twice at most.
    private static string? _dummyPasswordHash;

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
        var user = await FindUserAsync(userName);
        if (user is null || user.IsBuiltIn)
        {
            VerifyDummyPassword(passwordHasher, password);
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
            VerifyDummyPassword(passwordHasher, password);
        }

        var result = await signInManager.CheckPasswordSignInAsync(user, password, lockoutOnFailure: true);
        if (!result.Succeeded)
        {
            await RefuseAsync(context, user, wasLockedOut);
            return PasswordSignInOutcome.Refused;
        }

        return await SignInWithVerifiedPasswordAsync(context, user, isPersistent);
    }

    /// <summary>Logs that <paramref name="user"/> is locked out now and shows it in <paramref name="userStore"/>.</summary>
    public static async Task LogLockoutAsync(ILogger logger, UserStore userStore, ApplicationUser user)
    {
        AuthenticationEvents.LockedOut(logger, user.UserName ?? user.Id);
        await userStore.RefreshUserAsync(user.Id, CancellationToken.None);
    }

    // Only the seeded or reset administrator, until they set a password. The store confines the session to setting it, see
    // UserStore.RequiresPasswordChange.
    private async Task<PasswordSignInOutcome> SignInWithEmptyPasswordAsync(HttpContext context, ApplicationUser user, bool wasLockedOut)
    {
        if (!user.AllowsEmptyPassword || user.PasswordHash is not null || wasLockedOut)
        {
            VerifyDummyPassword(passwordHasher, string.Empty);
            await RefuseAsync(context, user, wasLockedOut);
            return PasswordSignInOutcome.Refused;
        }

        return await SignInWithVerifiedPasswordAsync(context, user, isPersistent: false);
    }

    private async Task<PasswordSignInOutcome> SignInWithVerifiedPasswordAsync(HttpContext context, ApplicationUser user, bool isPersistent)
    {
        // Only after the password is verified, so that the message reveals nothing to someone who does not know it. The
        // right password counts as no failed access.
        if (user.IsInitialPasswordExpired(timeProvider.GetUtcNow()))
        {
            AuthenticationEvents.SignInFailed(logger, user.UserName ?? user.Id, GetRemoteAddress(context));
            return PasswordSignInOutcome.InitialPasswordExpired;
        }

        var mustChangePassword = user.MustChangePassword;
        await signInManager.SignInWithClaimsAsync(user, isPersistent && !mustChangePassword, PasswordMethodClaims);
        await userStore.RecordSignInAsync(user.Id, CancellationToken.None);
        AuthenticationEvents.SignInSucceeded(logger, user.UserName ?? user.Id, GetRemoteAddress(context));
        return mustChangePassword ? PasswordSignInOutcome.SignedInToSetPassword : PasswordSignInOutcome.SignedIn;
    }

    // The user named by the typed name trimmed and lowercased, compared ordinally; null when the typed name holds a
    // character outside ASCII, breaks the NameRules or names no user.
    private async Task<ApplicationUser?> FindUserAsync(string typedUserName)
    {
        // Identity finds a name ignoring case, which maps some letters outside ASCII, such as the Kelvin sign, to ASCII ones.
        var trimmed = typedUserName.Trim();
        if (!Ascii.IsValid(trimmed))
        {
            return null;
        }

        var userName = trimmed.ToLowerInvariant();
        if (NameRules.GetNameError(userName, "user name") is not null)
        {
            return null;
        }

        var user = await userManager.FindByNameAsync(userName);
        return string.Equals(user?.UserName, userName, StringComparison.Ordinal) ? user : null;
    }

    // Verifies the password against a fixed hash, so that refusing an attempt without verifying a stored password, such as
    // for a user who does not exist, takes as long as refusing a wrong password.
    private static void VerifyDummyPassword(IPasswordHasher<ApplicationUser> passwordHasher, string password)
    {
        var dummyHash = _dummyPasswordHash ??= passwordHasher.HashPassword(DummyUser, Guid.NewGuid().ToString());
        _ = passwordHasher.VerifyHashedPassword(DummyUser, dummyHash, password);
    }

    // Logs a refused attempt for the user, null when no user has the typed name, and a lockout the attempt started.
    private async Task RefuseAsync(HttpContext context, ApplicationUser? user, bool wasLockedOut)
    {
        if (user is { IsBuiltIn: false } && !wasLockedOut && await userManager.IsLockedOutAsync(user))
        {
            await LogLockoutAsync(logger, userStore, user);
        }

        AuthenticationEvents.SignInFailed(logger, user?.UserName ?? UnknownUserName, GetRemoteAddress(context));
    }

    private static string GetRemoteAddress(HttpContext context) => context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
}
