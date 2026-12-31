using System.Security.Claims;
using HomeBlaze.Authentication.Components.Middleware;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace HomeBlaze.Authentication.Components.Sessions;

/// <summary>
/// Checks the session cookie on every request: at once against what the <see cref="UserStore"/> holds in memory, the
/// security stamp included, see <see cref="UserStore.IsSessionAllowed"/>, so that an endpoint outside the app does not
/// serve a session that a removal, a lock, a reset or a password change made through the store ended, and against the
/// stored security stamp every 5 minutes, see <see cref="SessionStampValidator"/>. A refused session is treated as not
/// signed in for that request only, and its cookie is kept, as is an automatic session that
/// <see cref="AuthenticationOptions.AutoSignIn"/> no longer allows; when it carries another stamp than the store holds for a
/// person, the store reloads that person, see <see cref="UserStore.RequestStampReload"/>. A renewal of the cookie, by
/// the stamp check or the sliding expiration, is not written for a refused session, nor when the store no longer allows
/// its session as the response starts.
/// </summary>
internal static class SessionValidation
{
    private static readonly object RenewedPrincipalKey = new();

    // Stored under RenewedPrincipalKey when the principal of the request was rejected: the cookie handler requests the
    // sliding renewal before the principal is validated and writes it even when the principal is rejected.
    private static readonly object RejectedPrincipal = new();

    /// <summary>Adds the checks to the Identity application cookie; call it after <c>AddIdentityCookies</c>.</summary>
    public static void AddSessionValidation(this IServiceCollection services)
    {
        services.Configure<SecurityStampValidatorOptions>(options => options.ValidationInterval = TimeSpan.FromMinutes(5));
        services.Replace(ServiceDescriptor.Scoped<ISecurityStampValidator, SessionStampValidator>());
        services.ConfigureApplicationCookie(options =>
        {
            var validateSecurityStamp = options.Events.OnValidatePrincipal;
            options.Events.OnValidatePrincipal = context =>
            {
                // Rejecting keeps the cookie, which an ended session presents in vain on every request: a parallel request
                // right after a password change carries the old stamp until the browser stored the new cookie. Until the
                // database is ready, only the requests that AuthenticationUnavailableMiddleware lets through, such as
                // static assets and the health endpoints, get here, and the users may not be loaded yet.
                if (!context.HttpContext.RequestServices.GetRequiredService<AuthenticationDatabase>().IsReady || IsOutdatedAutoSignIn(context) || !IsAllowedByStore(context))
                {
                    context.RejectPrincipal();
                    context.HttpContext.Items[RenewedPrincipalKey] = RejectedPrincipal;
                    return Task.CompletedTask;
                }

                return ValidateAsync(context, validateSecurityStamp);
            };

            var checkSlidingExpiration = options.Events.OnCheckSlidingExpiration;
            options.Events.OnCheckSlidingExpiration = async context =>
            {
                await checkSlidingExpiration(context);
                if (context.ShouldRenew)
                {
                    context.HttpContext.Items[RenewedPrincipalKey] = context.Principal;
                }
            };

            // A sign-in writes a cookie of its own, which carries the stamp it was built with, in place of the renewal.
            var signingIn = options.Events.OnSigningIn;
            options.Events.OnSigningIn = context =>
            {
                context.HttpContext.Items.Remove(RenewedPrincipalKey);
                return signingIn(context);
            };

            options.CookieManager = new RenewalCheckingCookieManager(options.CookieManager ?? new ChunkingCookieManager());
        });
    }

    private static async Task ValidateAsync(CookieValidatePrincipalContext context, Func<CookieValidatePrincipalContext, Task> validateSecurityStamp)
    {
        await validateSecurityStamp(context);
        if (context.Principal is null)
        {
            context.HttpContext.Items[RenewedPrincipalKey] = RejectedPrincipal;
        }
        else if (context.ShouldRenew)
        {
            context.HttpContext.Items[RenewedPrincipalKey] = context.Principal;
        }
    }

    private static bool IsOutdatedAutoSignIn(CookieValidatePrincipalContext context) => AutoSignInMiddleware.IsOutdatedSession(
        context.Properties, context.HttpContext.RequestServices.GetRequiredService<IOptions<AuthenticationOptions>>().Value.AutoSignIn);

    // A refused stamp of a person the store knows may be one the store missed, such as after a reload that failed once a
    // password change was committed, so the store reloads the user for the requests to come.
    private static bool IsAllowedByStore(CookieValidatePrincipalContext context)
    {
        if (context.Principal is not { } principal)
        {
            return true;
        }

        var userStore = context.HttpContext.RequestServices.GetRequiredService<UserStore>();
        if (UserIdentity.IsSessionAllowed(principal, userStore))
        {
            return true;
        }

        if (principal.FindFirstValue(HomeBlazeClaimTypes.UserId) is { } userId)
        {
            _ = userStore.RequestStampReload(userId, principal.FindFirstValue(HomeBlazeClaimTypes.SecurityStamp));
        }

        return false;
    }

    private static bool IsAllowedByStore(HttpContext context, ClaimsPrincipal principal) =>
        UserIdentity.IsSessionAllowed(principal, context.RequestServices.GetRequiredService<UserStore>());

    // The cookie handler writes a renewed cookie only as the response starts, which can be after a password change that a
    // request accepted before it did not see; its cookie with the old stamp would then replace the new cookie in the browser.
    private sealed class RenewalCheckingCookieManager(ICookieManager inner) : ICookieManager
    {
        public string? GetRequestCookie(HttpContext context, string key) => inner.GetRequestCookie(context, key);

        public void AppendResponseCookie(HttpContext context, string key, string? value, CookieOptions options)
        {
            if (context.Items.TryGetValue(RenewedPrincipalKey, out var renewed) &&
                (ReferenceEquals(renewed, RejectedPrincipal) || renewed is ClaimsPrincipal principal && !IsAllowedByStore(context, principal)))
            {
                return;
            }

            inner.AppendResponseCookie(context, key, value, options);
        }

        public void DeleteCookie(HttpContext context, string key, CookieOptions options) => inner.DeleteCookie(context, key, options);
    }
}
