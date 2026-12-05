using HomeBlaze.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;

namespace HomeBlaze.Authentication.Blazor;

/// <summary>
/// Refuses with 401 a request at or below the path of the external MCP endpoint without the key of the built-in user
/// <see cref="NameRules.McpUserName"/> as a bearer token, so every request while that user has no key, and then says how
/// the key is created. Refuses with 403 every request that carries an <c>Origin</c> header, as only a web page sends one,
/// and MCP clients are no web pages; a page whose host name points to this server (DNS rebinding) sends an origin equal
/// to the host of the request. With the key, a request reaches only an endpoint that allows anonymous access; any other
/// gets 404 below the path, 405 for a method other than POST, or 415. It grants nothing: what a client may do is decided
/// by the policy of that user's roles.
/// </summary>
/// <remarks>
/// Runs after <see cref="AuthenticationUnavailableMiddleware"/>, which refuses every request until the users are loaded,
/// as the key is not known before. Runs before authentication and authorization, so that these answers depend neither on
/// the session nor on the roles of <see cref="NameRules.AnonymousUserName"/>.
/// </remarks>
internal sealed class McpClientKeyMiddleware(RequestDelegate next, UserStore userStore, PathString mcpPath)
{
    private const string BearerPrefix = "Bearer ";

    private const string NoKeyMessage =
        $"This MCP endpoint is closed until it has a key. An administrator creates the key with the operation \"Create Key\" on the user \"{NameRules.McpUserName}\".";

    public Task InvokeAsync(HttpContext context)
    {
        if (!context.Request.Path.StartsWithSegments(mcpPath, out var pathBelow))
        {
            return next(context);
        }

        if (context.Request.Headers.Origin.Count > 0)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        }

        var authorization = context.Request.Headers.Authorization.ToString();
        if (authorization.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase) &&
            userStore.Verify(authorization[BearerPrefix.Length..].Trim()))
        {
            return context.GetEndpoint()?.Metadata.GetMetadata<IAllowAnonymous>() is not null
                ? next(context)
                : AnswerWithoutEndpointAsync(context, pathBelow);
        }

        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        context.Response.Headers.WWWAuthenticate = "Bearer";
        if (userStore.HasMcpKey)
        {
            return Task.CompletedTask;
        }

        context.Response.ContentType = "text/plain; charset=utf-8";
        return context.Response.WriteAsync(NoKeyMessage, context.RequestAborted);
    }

    // Must not be passed on: the fallback policy would redirect the client to the app. A client that opens the optional
    // event stream with GET stops only on 405, so it would take the page for the stream and open it again and again.
    private static Task AnswerWithoutEndpointAsync(HttpContext context, PathString pathBelow)
    {
        // Not left to routing, as a pattern that matches every path, such as that of the static assets in Development,
        // makes it answer 404, or allow the methods of that pattern as well.
        if (pathBelow.HasValue && pathBelow != "/")
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
        }
        else if (!HttpMethods.IsPost(context.Request.Method))
        {
            context.Response.Headers.Allow = HttpMethods.Post;
            context.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
        }
        else
        {
            context.Response.StatusCode = StatusCodes.Status415UnsupportedMediaType;
        }

        return Task.CompletedTask;
    }
}
