using HomeBlaze.Authentication.Data;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HomeBlaze.Authentication.Components.Sessions;

/// <summary>
/// Identity's check of the session cookie against the stored security stamp once the validation interval passed, which
/// renews the cookie with a principal built anew when the stamp matches, but only rejects the principal of the request
/// when it does not, and keeps the cookie.
/// </summary>
/// <remarks>
/// A parallel request right after a password change still carries the cookie with the old stamp before the browser stored
/// the new one; Identity's own validator would sign out and delete the cookie, ending the session that is valid.
/// </remarks>
internal sealed class SessionStampValidator(
    IOptions<SecurityStampValidatorOptions> options,
    SignInManager<ApplicationUser> signInManager,
    ILoggerFactory loggerFactory)
    : SecurityStampValidator<ApplicationUser>(options, signInManager, loggerFactory)
{
    /// <inheritdoc />
    public override async Task ValidateAsync(CookieValidatePrincipalContext context)
    {
        if (context.Properties.IssuedUtc is { } issuedUtc && TimeProvider.GetUtcNow() - issuedUtc <= Options.ValidationInterval)
        {
            return;
        }

        if (await VerifySecurityStamp(context.Principal) is { } user)
        {
            await SecurityStampVerified(user, context);
        }
        else
        {
            context.RejectPrincipal();
        }
    }
}
