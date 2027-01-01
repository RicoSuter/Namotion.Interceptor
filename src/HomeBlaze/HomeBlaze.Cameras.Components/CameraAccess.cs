using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Cameras.Abstractions;
using Namotion.Interceptor;

namespace HomeBlaze.Cameras.Components;

/// <summary>
/// What a viewer may see and do with an image source, for the tiles, the full screen view and the live video alike.
/// </summary>
internal static class CameraAccess
{
    /// <summary>What a view shows in place of the pictures when <see cref="CanView"/> is false.</summary>
    public const string DeniedMessage = "Your roles do not allow seeing this camera.";

    /// <summary>
    /// Gets whether the user may see the pictures and the live video of the source: they may read its
    /// <see cref="ICameraState.LatestImage"/>, or the source itself when it has none. False for a source that is not registered.
    /// </summary>
    public static bool CanView(this IUserPermissions permissions, object source) =>
        source is IInterceptorSubject subject &&
        (source is ICameraState ? permissions.CanRead(subject, nameof(ICameraState.LatestImage)) : permissions.CanRead(subject));

    /// <summary>Gets whether the user may run the operation that moves the camera.</summary>
    public static bool CanMove(this IUserPermissions permissions, ICameraMovementController controller) =>
        controller is IInterceptorSubject subject && permissions.CanInvoke(subject, nameof(ICameraMovementController.MoveAsync));

    /// <summary>Gets the title of the source when it has one that the user may read, otherwise the name of its type.</summary>
    public static string GetSourceTitle(this IUserPermissions permissions, IImageProvider source) =>
        permissions.Read(source as ITitleProvider, static provider => provider.Title, null) is { Length: > 0 } title ? title : source.GetType().Name;
}
