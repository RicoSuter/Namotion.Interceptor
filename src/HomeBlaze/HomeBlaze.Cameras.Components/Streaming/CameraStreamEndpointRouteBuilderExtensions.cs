using HomeBlaze.Abstractions;
using HomeBlaze.Cameras.Abstractions.Video;
using HomeBlaze.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace HomeBlaze.Cameras.Components.Streaming;

/// <summary>
/// Maps the endpoint that sends live video to the browser.
/// </summary>
public static class CameraStreamEndpointRouteBuilderExtensions
{
    /// <summary>
    /// Maps <c>/camera-streams/{path}?resolution=full|low</c>, a WebSocket with the live video of the
    /// <see cref="IVideoStreamProvider"/> at that route path, in full resolution when none is given. The application needs
    /// <c>UseWebSockets</c>. The messages are a text with the MIME type of the video, the header of a fragmented MP4, and
    /// then a media segment with each picture, with times that start at 0. The socket closes when the video ends, and with
    /// the reason when it cannot be opened.
    /// </summary>
    /// <remarks>
    /// A request is refused with 400 when it is not for a WebSocket or has another resolution, with 403 when its
    /// <c>Origin</c> is missing or has another authority than its <c>Host</c>, and with 404 when there is no video at the path.
    /// </remarks>
    /// <returns>The builder of the endpoint, for example to require authorization.</returns>
    public static IEndpointConventionBuilder MapCameraStreams(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapCameraStreams(new CameraStreamHandler());

    internal static IEndpointConventionBuilder MapCameraStreams(this IEndpointRouteBuilder endpoints, CameraStreamHandler handler) =>
        // A WebSocket over HTTP/2 is a CONNECT request.
        endpoints.MapMethods("/camera-streams/{**path}", [HttpMethods.Get, HttpMethods.Connect], context =>
        {
            // Without leading slashes, so that the path does not resolve as an absolute path of its own.
            var path = (context.Request.RouteValues["path"] as string)?.TrimStart('/') ?? string.Empty;
            var subject = context.RequestServices.GetRequiredService<SubjectPathResolver>().ResolveSubject(path, PathStyle.Route);
            return handler.HandleAsync(context, subject);
        });
}
