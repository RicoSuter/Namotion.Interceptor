using HomeBlaze.Authentication.Components.Accounts;
using HomeBlaze.Authentication.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Components.Endpoints;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;

namespace HomeBlaze.Authentication.Components.Middleware;

/// <summary>
/// Signs in the person <see cref="AuthenticationOptions.AutoSignIn"/> names, with a session that ends with the browser, when
/// a page of the app is requested without one, and renders that request signed in already, or leads back to its return URL
/// when it has one. Passes the request on unchanged when it names another host than
/// <see cref="RequestHosts.IsLocalhostOrAddress"/> allows, when the browser signed out, see <see cref="KeepSignedOut"/>, and
/// when that person does not exist, may not sign in or must change their password.
/// </summary>
internal sealed class AutoSignInMiddleware(RequestDelegate next, string userName)
{
    // Kept in the cookie of the session, with the user name of the setting as its value.
    private const string SessionMark = "HomeBlaze.AutoSignIn";

    private static readonly CookieBuilder SignedOutCookie = new()
    {
        Name = "HomeBlaze.SignedOut",
        HttpOnly = true,
        SameSite = SameSiteMode.Lax,
        SecurePolicy = CookieSecurePolicy.SameAsRequest
    };

    public async Task InvokeAsync(HttpContext context, UserManager<ApplicationUser> userManager, PasswordSignIn signIn)
    {
        if (IsPageWithoutSession(context) &&
            RequestHosts.IsLocalhostOrAddress(context.Request) &&
            !context.Request.Cookies.ContainsKey(SignedOutCookie.Name!) &&
            await FindUserAsync(userManager) is { } user)
        {
            var properties = new AuthenticationProperties { IsPersistent = false };
            properties.Items[SessionMark] = userName;
            await signIn.StartSessionAsync(context, user, properties);

            // The cookie handler leads back to the address that asked for a sign-in; rendering the page would replace that.
            if (context.Response.StatusCode == StatusCodes.Status302Found)
            {
                return;
            }
        }

        await next(context);
    }

    /// <summary>
    /// Whether the session with <paramref name="properties"/> was started by this middleware for another user than
    /// <paramref name="userName"/>, the one the setting names now, or null when it is not set.
    /// </summary>
    // A cookie outlives the setting, and an instance with a copy of the data folder accepts it as well.
    public static bool IsOutdatedSession(AuthenticationProperties properties, string? userName) =>
        properties.Items.TryGetValue(SessionMark, out var sessionUserName) && !string.Equals(sessionUserName, userName, StringComparison.Ordinal);

    /// <summary>Keeps the browser of the request from being signed in automatically until it is closed.</summary>
    public static void KeepSignedOut(HttpContext context) =>
        context.Response.Cookies.Append(SignedOutCookie.Name!, "true", SignedOutCookie.Build(context));

    // Only the pages carry this metadata, not the live connection of the app, which is mapped with them.
    private static bool IsPageWithoutSession(HttpContext context) =>
        context.User.Identity?.IsAuthenticated != true &&
        HttpMethods.IsGet(context.Request.Method) &&
        context.GetEndpoint()?.Metadata.GetMetadata<ComponentTypeMetadata>() is not null;

    // The person to sign in, or null when they do not exist or could not sign in with their password either. Nor when they
    // must change their password: that does not ask for the current one, so any visitor could take the account over.
    private async Task<ApplicationUser?> FindUserAsync(UserManager<ApplicationUser> userManager)
    {
        var user = await userManager.FindByNameAsync(userName);
        if (user is null || user.IsBuiltIn || user.MustChangePassword)
        {
            return null;
        }

        return await userManager.IsLockedOutAsync(user) ? null : user;
    }
}
