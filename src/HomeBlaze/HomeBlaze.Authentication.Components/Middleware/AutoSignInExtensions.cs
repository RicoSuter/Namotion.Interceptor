using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace HomeBlaze.Authentication.Components.Middleware;

/// <summary>Adds the <see cref="AutoSignInMiddleware"/>.</summary>
internal static class AutoSignInExtensions
{
    /// <summary>Adds the <see cref="AutoSignInMiddleware"/> when <see cref="AuthenticationOptions.AutoSignIn"/> is set; call it right after authentication.</summary>
    public static void UseAutoSignIn(this WebApplication app)
    {
        if (app.Services.GetRequiredService<IOptions<AuthenticationOptions>>().Value.AutoSignIn is { } userName)
        {
            app.UseMiddleware<AutoSignInMiddleware>(userName);
        }
    }
}
