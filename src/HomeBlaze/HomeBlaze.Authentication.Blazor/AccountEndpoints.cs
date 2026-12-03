using System.Text.Json.Serialization;
using HomeBlaze.Authentication.Data;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace HomeBlaze.Authentication.Blazor;

/// <summary>
/// The account endpoints, which the dialogs of the app post their forms to, and which an open page requests to keep its
/// session alive, as only a request, not a circuit, can set or renew the session cookie. Each form endpoint answers in
/// JSON: <c>{ "redirect": url }</c> to load next, or <c>{ "errors": [messages] }</c> with 400.
/// </summary>
public static class AccountEndpoints
{
    /// <summary>The path of the endpoint that signs a person in with their user name and password.</summary>
    public const string SignInPath = "/account/sign-in";

    /// <summary>The path of the endpoint that sets or changes the password of the signed-in person.</summary>
    public const string PasswordPath = "/account/password";

    /// <summary>The path of the endpoint that sets the display name of the signed-in person.</summary>
    public const string DisplayNamePath = "/account/display-name";

    /// <summary>The path of the endpoint that signs a person out.</summary>
    public const string LogoutPath = "/account/logout";

    /// <summary>The path of the endpoint that an open page of a signed-in person requests in the background, see <see cref="MapHomeBlazeAccountEndpoints"/>.</summary>
    public const string KeepAlivePath = "/account/keep-alive";

    private const string RootPath = "/";

    private const string TokenRefusal = "The form is outdated. Reload the page and try again.";

    /// <summary>
    /// Maps the account endpoints. All but the last need a valid antiforgery token, otherwise they answer 400 and change
    /// nothing:
    /// <list type="bullet">
    /// <item><c>POST</c> <see cref="SignInPath"/> (<c>userName</c>, <c>password</c>, <c>rememberMe</c>, <c>returnUrl</c>),
    /// which redirects to the safe return URL, see <see cref="ReturnUrls.GetSafe"/>, or to the root for a person who must
    /// set a password first.</item>
    /// <item><c>POST</c> <see cref="PasswordPath"/> for a signed-in person (<c>currentPassword</c>, <c>newPassword</c>,
    /// <c>confirmPassword</c>, <c>returnUrl</c>), which redirects to the safe return URL, or to the root once it signed
    /// out an ended session, also with 401 when the session is refused before the endpoint.</item>
    /// <item><c>POST</c> <see cref="DisplayNamePath"/> for a signed-in person (<c>displayName</c>, <c>returnUrl</c>), which
    /// redirects to the safe return URL, or to the root with 401 when the session is refused before the endpoint.</item>
    /// <item><c>POST</c> <see cref="LogoutPath"/>, which signs the person out and redirects to the root; a request that is
    /// not signed in, such as one whose session expired, is redirected without a token.</item>
    /// <item><c>GET</c> <see cref="KeepAlivePath"/>, which answers 204 to a signed-in session, whose cookie the sliding
    /// expiration renews as for any request, and 401 without a redirect to any other request, never cached; the pipeline
    /// refuses a person who must change their password with 403, see
    /// <see cref="AuthenticationWebExtensions.UseHomeBlazeWebAuthentication"/>.</item>
    /// </list>
    /// The first three are rate limited with <see cref="AuthenticationWebExtensions.LoginRateLimitPolicy"/>.
    /// </summary>
    public static IEndpointConventionBuilder MapHomeBlazeAccountEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints.MapGroup(string.Empty);
        group.MapPost(SignInPath, SignInAsync).AllowAnonymous().RequireRateLimiting(AuthenticationWebExtensions.LoginRateLimitPolicy);
        group.MapPost(PasswordPath, ChangePasswordAsync).RequireAuthorization().RequireRateLimiting(AuthenticationWebExtensions.LoginRateLimitPolicy);
        group.MapPost(DisplayNamePath, SetDisplayNameAsync).RequireAuthorization().RequireRateLimiting(AuthenticationWebExtensions.LoginRateLimitPolicy);
        group.MapPost(LogoutPath, LogoutAsync).AllowAnonymous();
        // Not behind the fallback policy, whose challenge would redirect a request that does not accept JSON to the app.
        group.MapGet(KeepAlivePath, KeepAlive).AllowAnonymous();
        return group;
    }

    private static async Task<IResult> SignInAsync(HttpContext context, IAntiforgery antiforgery, PasswordSignIn signIn)
    {
        if (await ReadValidFormAsync(context, antiforgery) is not { } form)
        {
            return Error(TokenRefusal);
        }

        var isPersistent = string.Equals(form["rememberMe"], "true", StringComparison.OrdinalIgnoreCase);
        return await signIn.SignInAsync(context, form["userName"].ToString(), form["password"].ToString(), isPersistent) switch
        {
            PasswordSignInOutcome.SignedIn => Redirect(ReturnUrls.GetSafe(form["returnUrl"])),
            // The root shows the dialog that sets the password, while any other address answers 403.
            PasswordSignInOutcome.SignedInToSetPassword => Redirect(RootPath),
            PasswordSignInOutcome.InitialPasswordExpired => Error(PasswordSignIn.InitialPasswordExpiredMessage),
            _ => Error(PasswordSignIn.RefusalMessage)
        };
    }

    private static async Task<IResult> ChangePasswordAsync(HttpContext context, IAntiforgery antiforgery, PasswordChange passwordChange)
    {
        if (await ReadValidFormAsync(context, antiforgery) is not { } form)
        {
            return Error(TokenRefusal);
        }

        var (outcome, errors) = await passwordChange.ChangeAsync(
            context, form["currentPassword"].ToString(), form["newPassword"].ToString(), form["confirmPassword"].ToString());
        return outcome switch
        {
            PasswordChangeOutcome.Changed => Redirect(ReturnUrls.GetSafe(form["returnUrl"])),
            PasswordChangeOutcome.Refused => Errors(errors),
            _ => Redirect(RootPath)
        };
    }

    private static async Task<IResult> SetDisplayNameAsync(
        HttpContext context, IAntiforgery antiforgery, SignInManager<ApplicationUser> signInManager, UserStore userStore)
    {
        if (await ReadValidFormAsync(context, antiforgery) is not { } form)
        {
            return Error(TokenRefusal);
        }

        // The session of this request passed the session check against the store already; the store refuses a principal
        // without a user id as an unknown user.
        var userId = signInManager.UserManager.GetUserId(context.User) ?? string.Empty;
        var result = await userStore.SetOwnDisplayNameAsync(userId, form["displayName"].ToString(), context.RequestAborted);
        return result.Succeeded
            ? Redirect(ReturnUrls.GetSafe(form["returnUrl"]))
            : Error(result.Error ?? "The display name could not be set.");
    }

    private static async Task<IResult> LogoutAsync(HttpContext context, IAntiforgery antiforgery, SignInManager<ApplicationUser> signInManager)
    {
        var redirect = Results.LocalRedirect("~/");
        if (context.User.Identity?.IsAuthenticated != true)
        {
            return redirect;
        }

        if (!await antiforgery.IsRequestValidAsync(context))
        {
            return Results.BadRequest();
        }

        await signInManager.SignOutAsync();
        return redirect;
    }

    private static IResult KeepAlive(HttpContext context)
    {
        context.Response.Headers.CacheControl = "no-store";
        return context.User.Identity?.IsAuthenticated == true ? TypedResults.NoContent() : TypedResults.Unauthorized();
    }

    // The form when it is one and holds a valid antiforgery token; otherwise null.
    private static async Task<IFormCollection?> ReadValidFormAsync(HttpContext context, IAntiforgery antiforgery)
    {
        // The answers hold what a person typed wrong, so they must not be cached.
        context.Response.Headers.CacheControl = "no-store";
        if (!context.Request.HasFormContentType || !await antiforgery.IsRequestValidAsync(context))
        {
            return null;
        }

        return await context.Request.ReadFormAsync(context.RequestAborted);
    }

    /// <summary>
    /// Answers a request to <see cref="PasswordPath"/> or <see cref="DisplayNamePath"/> that has no session, such as one whose
    /// cookie was refused, with <paramref name="statusCode"/> and the root to load, where the app signs in again, and
    /// returns true; returns false for any other request.
    /// </summary>
    internal static async Task<bool> TryAnswerWithoutSessionAsync(HttpContext context, int statusCode)
    {
        if (!context.Request.Path.Equals(PasswordPath) && !context.Request.Path.Equals(DisplayNamePath))
        {
            return false;
        }

        await TypedResults.Json(new AccountRedirect(RootPath), AccountJsonContext.Default.AccountRedirect, statusCode: statusCode).ExecuteAsync(context);
        return true;
    }

    private static IResult Redirect(string url) =>
        TypedResults.Json(new AccountRedirect(url), AccountJsonContext.Default.AccountRedirect);

    private static IResult Error(string message) => Errors([message]);

    private static IResult Errors(IReadOnlyList<string> messages) =>
        TypedResults.Json(new AccountErrors(messages), AccountJsonContext.Default.AccountErrors, statusCode: StatusCodes.Status400BadRequest);

    /// <summary>Registers the services of the endpoints and of the dialogs that post to them.</summary>
    internal static void AddAccountEndpointServices(this IServiceCollection services)
    {
        services.AddScoped<PasswordSignIn>();
        services.AddScoped<PasswordChange>();
        services.AddScoped<Components.RequestTransport>();
    }
}

internal sealed record AccountRedirect(string Redirect);

internal sealed record AccountErrors(IReadOnlyList<string> Errors);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(AccountRedirect))]
[JsonSerializable(typeof(AccountErrors))]
internal sealed partial class AccountJsonContext : JsonSerializerContext;
