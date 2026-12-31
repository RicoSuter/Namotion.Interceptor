using HomeBlaze.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace HomeBlaze.Authentication.Components.Middleware;

/// <summary>
/// Answers every request at and below the path of the external MCP endpoint by the key of the built-in user
/// <see cref="BuiltInUsers.McpName"/>, as documented on the <c>mcpPath</c> parameter of
/// <see cref="AuthenticationWebExtensions.UseHomeBlazeWebAuthentication"/>; it grants nothing.
/// </summary>
/// <remarks>
/// Runs after <see cref="AuthenticationUnavailableMiddleware"/>, which refuses every request until the users are loaded,
/// as the key is not known before. Runs before authentication and authorization, so that these answers depend neither on
/// the session nor on the roles of <see cref="BuiltInUsers.AnonymousName"/>.
/// </remarks>
internal sealed class McpClientKeyMiddleware(RequestDelegate next, UserStore userStore, IOptions<AuthenticationOptions> options, PathString mcpPath)
{
    private const string BearerScheme = "Bearer";

    private const string BearerPrefix = BearerScheme + " ";

    private const string NoKeyMessage =
        $"This MCP endpoint is closed until it has a key. An administrator creates the key with the operation \"Create Key\" on the user \"{BuiltInUsers.McpName}\".";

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
        if (HasKey(authorization) || IsAcceptedWithoutKey(context.Request, authorization))
        {
            return context.GetEndpoint()?.Metadata.GetMetadata<IAllowAnonymous>() is not null
                ? next(context)
                : AnswerWithoutEndpointAsync(context, pathBelow);
        }

        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        context.Response.Headers.WWWAuthenticate = BearerScheme;
        if (userStore.HasMcpKey)
        {
            return Task.CompletedTask;
        }

        context.Response.ContentType = "text/plain; charset=utf-8";
        return context.Response.WriteAsync(NoKeyMessage, context.RequestAborted);
    }

    private bool HasKey(string authorization) =>
        authorization.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase) &&
        userStore.Verify(authorization[BearerPrefix.Length..].Trim());

    // A client whose configuration takes the key from a variable that is not set sends the scheme alone.
    private static bool IsWithoutKey(string authorization) =>
        string.IsNullOrWhiteSpace(authorization) || string.Equals(authorization.Trim(), BearerScheme, StringComparison.OrdinalIgnoreCase);

    // A key that is sent must be right, and a setting that names no person, such as "false" or a mistyped name, opens nothing.
    private bool IsAcceptedWithoutKey(HttpRequest request, string authorization) =>
        options.Value.AutoSignIn is { } userName &&
        userStore.IsActivePerson(userName) &&
        IsWithoutKey(authorization) &&
        RequestHosts.IsLocalhostOrAddress(request);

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
