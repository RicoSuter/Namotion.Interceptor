using HomeBlaze.Cameras.Abstractions.Video;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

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
    /// then a media segment with each picture, with times that start at 0. A text that does not start with <c>video/</c>
    /// is the reason why the video cannot be opened. The socket closes after it, and when the video ends. It closes with the
    /// status 1003 when the video is not H.264, which no browser can play from here, and with 1008 a few seconds after the user
    /// may no longer see the video, also because they were locked or removed or their password changed.
    /// </summary>
    /// <remarks>
    /// A request is refused with 400 when it is not for a WebSocket or has another resolution, with 403 when its
    /// <c>Origin</c> is missing or not the website of its <c>Host</c>, and with 404 when there is no video at the path that the user of
    /// the request may see: one whose <c>LatestImage</c>, or the subject itself when it has none, they may read.
    /// </remarks>
    /// <returns>The builder of the endpoint, for example to require that the user is signed in.</returns>
    public static IEndpointConventionBuilder MapCameraStreams(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapCameraStreams(new CameraStreamHandler());

    internal static IEndpointConventionBuilder MapCameraStreams(this IEndpointRouteBuilder endpoints, CameraStreamHandler handler) =>
        // A WebSocket over HTTP/2 is a CONNECT request.
        endpoints.MapMethods("/camera-streams/{**path}", [HttpMethods.Get, HttpMethods.Connect], handler.HandleAsync);
}
