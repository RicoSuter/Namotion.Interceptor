using System.Net;
using HomeBlaze.Authentication.Components.Middleware;
using HomeBlaze.Authentication.Components.Permissions;
using HomeBlaze.Authentication.Components.RateLimiting;
using HomeBlaze.Authentication.Components.Sessions;
using HomeBlaze.Authorization;
using HomeBlaze.Authorization.Abstractions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace HomeBlaze.Authentication.Components;

/// <summary>Adds the sign-in of people to the web application: the session cookie, the fallback policy and the request pipeline.</summary>
public static class AuthenticationWebExtensions
{
    /// <summary>The rate limiter policy of the sign-in, password and display name endpoints; <see cref="LoginRateLimit"/> describes its limits.</summary>
    internal const string LoginRateLimitPolicy = "homeblaze-login";

    /// <summary>
    /// The rate limiter policy of the pages of the app and its live connection for requests that are not signed in;
    /// <see cref="UiStartRateLimit"/> describes its limits.
    /// </summary>
    internal const string UiStartRateLimitPolicy = "homeblaze-ui-start";

    // Where a challenge or a refusal leads: the app, whose gate shows the dialog that signs in.
    private const string AppRootPath = "/";

    /// <summary>
    /// Adds the Identity application cookie as the session (<c>HttpOnly</c>, <c>SameSite=Lax</c>, secure as the request,
    /// 14 days sliding; a challenge or refusal redirects to the root of the app, where its dialogs sign in, or answers a
    /// request that accepts JSON with 403, or with 401 and <c>{ "redirect": "/" }</c>), the <see cref="HomeBlazeAccessRequirement"/> as the fallback policy, the
    /// services of the account endpoints, the <see cref="LoginRateLimitPolicy"/> and <see cref="UiStartRateLimitPolicy"/>
    /// and the trusted reverse proxies of <see cref="AuthenticationOptions"/>, and per circuit the revalidated
    /// authentication state, the <see cref="CurrentUser"/>, the <see cref="PolicyUserPermissions"/> as
    /// <see cref="IUserPermissions"/>, and of that user the <see cref="IUserAdministration"/> and the
    /// <see cref="IRoleStore"/>, a <see cref="RoleAdministration"/> that logs each change as made by them. Requires
    /// <c>AddHomeBlazeAuthentication</c>; call it after the HomeBlaze services, whose permissions it replaces.
    /// </summary>
    public static IServiceCollection AddHomeBlazeWebAuthentication(this IServiceCollection services)
    {
        services.AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies();
        services.ConfigureApplicationCookie(options =>
        {
            options.Cookie.Name = "HomeBlaze.Session";
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
            options.ExpireTimeSpan = TimeSpan.FromDays(14);
            options.SlidingExpiration = true;
            options.LoginPath = AppRootPath;
            options.LogoutPath = AccountEndpoints.LogoutPath;
            options.AccessDeniedPath = AppRootPath;
            options.Events.OnRedirectToLogin = context => RedirectOrAnswerAsync(context, StatusCodes.Status401Unauthorized);
            options.Events.OnRedirectToAccessDenied = context => RedirectOrAnswerAsync(context, StatusCodes.Status403Forbidden);
        });
        services.AddSessionValidation();

        services.AddAuthorization(options =>
        {
            var policy = new AuthorizationPolicyBuilder().AddRequirements(new HomeBlazeAccessRequirement()).Build();
            options.AddPolicy(HomeBlazeAccessRequirement.PolicyName, policy);
            options.FallbackPolicy = policy;
        });
        services.AddSingleton<IAuthorizationHandler, HomeBlazeAccessHandler>();
        services.AddCascadingAuthenticationState();
        services.AddPermissionServices();
        services.AddAccountEndpointServices();
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(LoginRateLimitPolicy, LoginRateLimit.GetPartition);
            options.AddPolicy(UiStartRateLimitPolicy, UiStartRateLimit.GetPartition);
        });

        services.AddOptions<ForwardedHeadersOptions>()
            .Configure<IOptions<AuthenticationOptions>>((options, authentication) => ConfigureForwardedHeaders(options, authentication.Value));
        return services;
    }

    /// <summary>
    /// Applies the forwarded headers of the reverse proxies trusted in <see cref="AuthenticationOptions"/>, none when none
    /// is configured. Call it first, before the
    /// exception handler, HSTS and HTTPS redirection, which read the scheme and host it sets.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// <c>ASPNETCORE_FORWARDEDHEADERS_ENABLED</c> is <c>true</c>, or a trusted network or proxy is not a valid network or address; the message names the setting.
    /// </exception>
    public static WebApplication UseHomeBlazeForwardedHeaders(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        // ASP.NET Core would add a second forwarded headers pass at the start of the pipeline, which lets a client in a listed network choose its address.
        // The framework reads the host setting FORWARDEDHEADERS_ENABLED (environment variable ASPNETCORE_FORWARDEDHEADERS_ENABLED) and enables it for "true" in any casing only.
        if (string.Equals("true", app.Configuration["FORWARDEDHEADERS_ENABLED"], StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "ASPNETCORE_FORWARDEDHEADERS_ENABLED is not supported: HomeBlaze applies forwarded headers itself. " +
                "Remove it and list the proxy in Authentication:ForwardedHeadersKnownNetworks or Authentication:ForwardedHeadersKnownProxies.");
        }

        // Read now, so that an invalid setting stops the start instead of failing the first request.
        if (app.Services.GetRequiredService<IOptions<ForwardedHeadersOptions>>().Value.ForwardedHeaders != ForwardedHeaders.None)
        {
            app.UseForwardedHeaders();
        }

        return app;
    }

    /// <summary>
    /// Adds the request pipeline of sign-in: "authentication unavailable" while the database cannot be used, the key
    /// check of the external MCP endpoint, authentication, the automatic sign-in of
    /// <see cref="AuthenticationOptions.AutoSignIn"/> when it is set, the refusal of every other endpoint than the app and the
    /// password, sign-out and keep-alive endpoints while a person must change their password, authorization with the
    /// fallback policy, rate limiting and the origin check of the Blazor hub. Call it after HTTPS redirection and before
    /// antiforgery, map the account endpoints with <see cref="AccountEndpoints.MapHomeBlazeAccountEndpoints"/>, and the
    /// app with <see cref="WithHomeBlazeAccountGate"/>.
    /// </summary>
    /// <param name="app">The application.</param>
    /// <param name="mcpPath">
    /// The path of the external MCP endpoint, or null when there is none. At and below it, whatever the method and the
    /// session, every request that carries an <c>Origin</c> header, which web pages send, is refused with 403, and any
    /// other without the key of the MCP user as a bearer token with 401, so every one while that user has no key, and the
    /// answer says how the key is created. While <see cref="AuthenticationOptions.AutoSignIn"/> names an
    /// active person (<see cref="UserStore.IsActivePerson"/>), a request that names the server as <c>localhost</c> or by an
    /// IP address and carries no key at all is accepted as with the key. With
    /// the key, a request reaches only an endpoint that allows anonymous access, which the MCP endpoint must do, as it is
    /// not authenticated with the session cookie, and must take only JSON with POST. Any other request gets 404 below the
    /// path, 405 for another method and 415 for another content type. With the session of a person who must change their
    /// password, a request with the key that reaches an endpoint is refused with 403.
    /// </param>
    /// <exception cref="ArgumentException"><paramref name="mcpPath"/> is empty, does not start with a slash or ends with one.</exception>
    public static WebApplication UseHomeBlazeWebAuthentication(this WebApplication app, string? mcpPath = null)
    {
        ArgumentNullException.ThrowIfNull(app);

        // A string, as null converts to an empty PathString in a conditional expression. Every path starts with an empty
        // one, so the key check would refuse the whole app, and none with one that ends with a slash, so it would be skipped.
        if (mcpPath is not null && (mcpPath.Length < 2 || mcpPath[0] != '/' || mcpPath[^1] == '/'))
        {
            throw new ArgumentException("The path of the MCP endpoint must start with a slash, name a segment and not end with a slash; pass null when there is no endpoint.", nameof(mcpPath));
        }

        app.UseMiddleware<AuthenticationUnavailableMiddleware>();
        if (mcpPath is not null)
        {
            // Before authentication and authorization, as no session and no challenge may answer in place of the key.
            app.UseMiddleware<McpClientKeyMiddleware>(new PathString(mcpPath));
        }

        app.UseAuthentication();
        app.UseAutoSignIn();
        app.UseMiddleware<MustChangePasswordMiddleware>();
        app.UseAuthorization();
        app.UseRateLimiter();
        app.UseMiddleware<BlazorOriginCheckMiddleware>();
        return app;
    }

    /// <summary>
    /// Opens the pages of the app and its live connection to visitors who are not signed in, rate limited with
    /// <see cref="UiStartRateLimitPolicy"/>, as the gate of the app (<see cref="Components.AccountGate"/>) decides what
    /// they see: nothing but the dialog that signs them in, unless the built-in user <c>anonymous</c> holds roles. Every
    /// other endpoint keeps the fallback policy <see cref="HomeBlazeAccessRequirement"/>.
    /// </summary>
    public static RazorComponentsEndpointConventionBuilder WithHomeBlazeAccountGate(this RazorComponentsEndpointConventionBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.AllowAnonymous();
        builder.RequireRateLimiting(UiStartRateLimitPolicy);
        builder.WithMetadata(MustChangePasswordExemptMetadata.Instance);
        return builder;
    }

    // The dialogs post with fetch and read the answer, which a redirect to the app would replace with its page.
    private static async Task RedirectOrAnswerAsync(RedirectContext<CookieAuthenticationOptions> context, int statusCode)
    {
        if (!context.Request.Headers.Accept.Any(accept => accept?.Contains("application/json", StringComparison.OrdinalIgnoreCase) == true))
        {
            context.Response.Redirect(context.RedirectUri);
            return;
        }

        if (statusCode == StatusCodes.Status401Unauthorized)
        {
            await AccountEndpoints.AnswerWithoutSessionAsync(context.HttpContext);
            return;
        }

        context.Response.StatusCode = statusCode;
    }

    // Without a trusted proxy no forwarded header is applied, as any client could send one to spoof its address,
    // scheme or host.
    private static void ConfigureForwardedHeaders(ForwardedHeadersOptions options, AuthenticationOptions authentication)
    {
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
        if (authentication.ForwardedHeadersKnownNetworks.Length == 0 && authentication.ForwardedHeadersKnownProxies.Length == 0)
        {
            options.ForwardedHeaders = ForwardedHeaders.None;
            return;
        }

        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
        foreach (var network in authentication.ForwardedHeadersKnownNetworks)
        {
            options.KnownIPNetworks.Add(System.Net.IPNetwork.TryParse(network, out var parsed)
                ? parsed
                : throw new InvalidOperationException(
                    $"The setting {AuthenticationOptions.SectionName}:{nameof(AuthenticationOptions.ForwardedHeadersKnownNetworks)} contains '{network}', which is no network in CIDR notation such as 10.0.0.0/8."));
        }

        foreach (var proxy in authentication.ForwardedHeadersKnownProxies)
        {
            options.KnownProxies.Add(IPAddress.TryParse(proxy, out var parsed)
                ? parsed
                : throw new InvalidOperationException(
                    $"The setting {AuthenticationOptions.SectionName}:{nameof(AuthenticationOptions.ForwardedHeadersKnownProxies)} contains '{proxy}', which is no IP address."));
        }
    }

}
