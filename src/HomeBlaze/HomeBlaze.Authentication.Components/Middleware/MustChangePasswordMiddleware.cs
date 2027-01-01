using HomeBlaze.Authentication.Components.Sessions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticAssets;

namespace HomeBlaze.Authentication.Components.Middleware;

/// <summary>
/// Refuses with 403 every request of a person who must change their password, see
/// <see cref="UserIdentity.RequiresPasswordChange"/>, except the endpoints that carry
/// <see cref="MustChangePasswordExemptMetadata"/>, among them the pages of the app and its live connection, whose gate
/// shows only the dialog that sets the password, and static assets of the host, which include the framework files below
/// <c>/_framework</c> and <c>/_content</c>. It sees a request for the external MCP endpoint only after
/// <see cref="McpClientKeyMiddleware"/> passed it on.
/// </summary>
internal sealed class MustChangePasswordMiddleware(RequestDelegate next, UserStore userStore)
{
    public Task InvokeAsync(HttpContext context)
    {
        if (UserIdentity.From(context.User).RequiresPasswordChange(userStore) && !IsExempt(context))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        }

        return next(context);
    }

    private static bool IsExempt(HttpContext context)
    {
        var endpoint = context.GetEndpoint();
        return endpoint?.Metadata.GetMetadata<MustChangePasswordExemptMetadata>() is not null ||
            endpoint?.Metadata.GetMetadata<StaticAssetDescriptor>() is not null;
    }
}
