using HomeBlaze.Abstractions;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Cameras.Abstractions.Video;
using HomeBlaze.Services;
using HomeBlaze.Services.Navigation;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace HomeBlaze.Cameras.Components.Streaming;

/// <summary>
/// Decides which video a request may see, with the permissions that an <see cref="IRequestUserPermissionsFactory"/> creates for
/// the user of the request, or else the <see cref="IUserPermissions"/> of the request.
/// </summary>
internal static class CameraStreamAccess
{
    /// <summary>Gets the video at the path of the request, or null when there is none that its user may see now, as their roles and session are at this moment.</summary>
    public static IVideoStreamProvider? TryGetVideo(HttpContext context)
    {
        var path = UrlPaths.EscapeRouteValue(context.Request.RouteValues["path"] as string);
        var permissions = GetPermissions(context);
        var subject = context.RequestServices.GetRequiredService<SubjectPathResolver>()
            .ResolveReadableSubject(path, PathStyle.Route, relativeTo: null, permissions);
        return subject is IVideoStreamProvider video && permissions.CanView(video) ? video : null;
    }

    private static IUserPermissions GetPermissions(HttpContext context)
    {
        var services = context.RequestServices;
        return services.GetService<IRequestUserPermissionsFactory>()?.Create(context.User) ?? services.GetRequiredService<IUserPermissions>();
    }
}
