using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.StaticAssets;
using Microsoft.Extensions.Options;

namespace HomeBlaze.Authentication.Blazor;

/// <summary>
/// Refuses with 403 every request of a person who must change their password, see
/// <see cref="UserIdentity.RequiresPasswordChange"/>, except the pages of the app and its live connection, whose gate
/// shows only the dialog that sets the password, the endpoints that carry <see cref="MustChangePasswordExemptMetadata"/>
/// (<see cref="AccountEndpoints.PasswordPath"/>, <see cref="AccountEndpoints.LogoutPath"/> and
/// <see cref="AccountEndpoints.KeepAlivePath"/>), the framework files below <c>/_framework</c> and <c>/_content</c>, and
/// static assets. It sees a request for the external MCP endpoint only after
/// <see cref="McpClientKeyMiddleware"/> passed it on.
/// </summary>
internal sealed class MustChangePasswordMiddleware(RequestDelegate next, UserStore userStore, IOptions<IdentityOptions> identityOptions)
{
    private static readonly PathString FrameworkPath = new("/_framework");
    private static readonly PathString ContentPath = new("/_content");

    private readonly string _userIdClaimType = identityOptions.Value.ClaimsIdentity.UserIdClaimType;

    public Task InvokeAsync(HttpContext context)
    {
        if (UserIdentity.From(context.User, _userIdClaimType).RequiresPasswordChange(userStore) && !IsExempt(context))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        }

        return next(context);
    }

    private static bool IsExempt(HttpContext context)
    {
        var endpoint = context.GetEndpoint();
        return endpoint?.Metadata.GetMetadata<AppEndpointMetadata>() is not null ||
            endpoint?.Metadata.GetMetadata<MustChangePasswordExemptMetadata>() is not null ||
            endpoint?.Metadata.GetMetadata<StaticAssetDescriptor>() is not null ||
            IsFrameworkPath(context.Request.Path);
    }

    private static bool IsFrameworkPath(PathString path) =>
        path.StartsWithSegments(FrameworkPath, StringComparison.OrdinalIgnoreCase) ||
        path.StartsWithSegments(ContentPath, StringComparison.OrdinalIgnoreCase);
}
