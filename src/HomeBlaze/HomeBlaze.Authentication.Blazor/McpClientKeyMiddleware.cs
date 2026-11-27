using HomeBlaze.Authorization;
using Microsoft.AspNetCore.Http;

namespace HomeBlaze.Authentication.Blazor;

/// <summary>
/// Refuses with 401 a request to the external MCP endpoint without the key of the built-in user
/// <see cref="NameRules.McpUserName"/> as a bearer token while that user has a key; passes every request while it has
/// none. Refuses with 403 every request that carries an <c>Origin</c> header, as only a web page sends one, and MCP
/// clients are no web pages; a page whose host name points to this server (DNS rebinding) sends an origin equal to the
/// host of the request. It grants nothing: what a client may do is decided by the policy of that user's roles.
/// </summary>
/// <remarks>
/// Runs after <see cref="AuthenticationUnavailableMiddleware"/>, which refuses every request until the users are loaded,
/// as whether a key exists is not known before.
/// </remarks>
internal sealed class McpClientKeyMiddleware(RequestDelegate next, UserStore userStore)
{
    private const string BearerPrefix = "Bearer ";

    public Task InvokeAsync(HttpContext context)
    {
        if (context.Request.Headers.Origin.Count > 0)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        }

        if (userStore.RequiresKey)
        {
            var authorization = context.Request.Headers.Authorization.ToString();
            if (!authorization.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase) ||
                !userStore.Verify(authorization[BearerPrefix.Length..].Trim()))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                context.Response.Headers.WWWAuthenticate = "Bearer";
                return Task.CompletedTask;
            }
        }

        return next(context);
    }
}
