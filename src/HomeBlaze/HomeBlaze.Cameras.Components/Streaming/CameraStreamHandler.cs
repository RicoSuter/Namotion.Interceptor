using System.Buffers;
using System.Net.WebSockets;
using System.Text;
using System.Text.Unicode;
using HomeBlaze.Abstractions;
using HomeBlaze.Cameras.Abstractions.Video;
using HomeBlaze.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Namotion.Interceptor;

namespace HomeBlaze.Cameras.Components.Streaming;

/// <summary>
/// Sends live video to one browser per request, see <see cref="CameraStreamEndpointRouteBuilderExtensions.MapCameraStreams(Microsoft.AspNetCore.Routing.IEndpointRouteBuilder)"/>.
/// </summary>
internal sealed class CameraStreamHandler
{
    private const int MaximumReasonSize = 123; // Of a close message, RFC 6455

    /// <summary>The time without a message from the browser after which it is asked for a sign of life.</summary>
    public TimeSpan KeepAliveInterval { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>The time that the browser has to answer that.</summary>
    public TimeSpan KeepAliveTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>The time after which a message that cannot be sent ends the connection.</summary>
    public TimeSpan SendTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>The time that the browser has to confirm the end, which also delays a shutdown.</summary>
    public TimeSpan CloseTimeout { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>Sends the video at the requested path until it ends, the browser leaves or the application stops.</summary>
    public async Task HandleAsync(HttpContext context)
    {
        VideoResolution? resolution = context.Request.Query["resolution"].ToString() switch
        {
            "" or "full" => VideoResolution.Full,
            "low" => VideoResolution.Low,
            _ => null
        };

        if (!context.WebSockets.IsWebSocketRequest || resolution is null)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
        }
        else if (!IsSameOrigin(context.Request))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
        }
        else if (ResolveSubject(context) is not IVideoStreamProvider provider)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
        }
        else
        {
            await StreamAsync(context, provider, new VideoStreamRequest { Resolution = resolution.Value });
        }
    }

    // Browsers let any website open a WebSocket, and only this header tells which one it is. The raw host is read the same way
    // as the origin, because HttpRequest.Host decodes international names and keeps a default port.
    private static bool IsSameOrigin(HttpRequest request) =>
        Uri.TryCreate(request.Headers.Origin, UriKind.Absolute, out var origin) &&
        origin.Scheme is "http" or "https" &&
        Uri.TryCreate($"{origin.Scheme}://{request.Headers.Host}", UriKind.Absolute, out var host) &&
        origin.Authority == host.Authority;

    // Only for a request of the same origin, because it reads properties of the subjects on the path.
    private static IInterceptorSubject? ResolveSubject(HttpContext context)
    {
        // Without leading slashes, so that the path does not resolve as an absolute path of its own.
        var path = (context.Request.RouteValues["path"] as string)?.TrimStart('/') ?? string.Empty;
        return context.RequestServices.GetRequiredService<SubjectPathResolver>().ResolveSubject(path, PathStyle.Route);
    }

    private async Task StreamAsync(HttpContext context, IVideoStreamProvider provider, VideoStreamRequest request)
    {
        // Set here and not for the application, where they would also apply to the connections of Blazor.
        using var socket = await context.WebSockets.AcceptWebSocketAsync(
            new WebSocketAcceptContext { KeepAliveInterval = KeepAliveInterval, KeepAliveTimeout = KeepAliveTimeout });

        var stopping = context.RequestServices.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;
        using var viewing = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, stopping);
        using var receiving = new CancellationTokenSource();
        var closed = ReceiveUntilClosedAsync(socket, viewing, receiving.Token);

        var status = WebSocketCloseStatus.InternalServerError;
        string? reason = null;
        try
        {
            (status, reason) = await PlayAsync(socket, provider, request, viewing);
        }
        catch (Exception exception) when (exception is OperationCanceledException or WebSocketException)
        {
            // The browser left or is too slow, or the application stops.
            status = stopping.IsCancellationRequested ? WebSocketCloseStatus.EndpointUnavailable : WebSocketCloseStatus.NormalClosure;
        }
        finally
        {
            receiving.CancelAfter(CloseTimeout);
            await CloseAsync(socket, status, reason, receiving.Token);
            await closed;
        }
    }

    /// <summary>Sends the video until it ends. Returns the status to close with, and the reason when the video cannot be played.</summary>
    private async Task<(WebSocketCloseStatus Status, string? Reason)> PlayAsync(
        WebSocket socket, IVideoStreamProvider provider, VideoStreamRequest request, CancellationTokenSource viewing)
    {
        IVideoStream video;
        try
        {
            video = await provider.OpenVideoStreamAsync(request, viewing.Token);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The camera cannot be reached, or it is stopped.
            return (WebSocketCloseStatus.InternalServerError, Shorten(exception.Message));
        }

        await using (video)
        {
            var format = video.Format;
            if (!format.Codec.StartsWith("avc1.", StringComparison.Ordinal))
            {
                // Before the type, which a browser could take. Another attempt is of no use, and this status says so.
                return (WebSocketCloseStatus.InvalidMessageType, "Only H.264 video can be played.");
            }

            await SendAsync(socket, Encoding.ASCII.GetBytes($"video/mp4; codecs=\"{format.Codec}\""), WebSocketMessageType.Text, viewing);
            await SendAsync(socket, FragmentedMp4.CreateHeader(format.ParameterSets, format.Width, format.Height), WebSocketMessageType.Binary, viewing);

            VideoFrame? previous = null;
            var sequenceNumber = 0;
            var decodeTime = 0L;
            await foreach (var frame in video.ReadFramesAsync(viewing.Token))
            {
                // Only the next picture tells how long one is shown. With a guess that is too short, a browser drops
                // everything until the next key frame.
                if (previous is not null)
                {
                    // At most a second, so that a lost connection leaves no gap in which the player would stop.
                    var duration = (int)Math.Clamp(GetTime(frame) - GetTime(previous), 1, FragmentedMp4.TimeScale);
                    var fragment = new ArrayBufferWriter<byte>();
                    FragmentedMp4.WriteFragment(fragment, ++sequenceNumber, decodeTime, duration, previous.Units, previous.IsKeyFrame);
                    await SendAsync(socket, fragment.WrittenMemory, WebSocketMessageType.Binary, viewing);
                    decodeTime += duration;
                }

                previous = frame;
            }

            return (WebSocketCloseStatus.NormalClosure, null);
        }
    }

    private static long GetTime(VideoFrame frame) => (long)Math.Round(frame.Timestamp.TotalSeconds * FragmentedMp4.TimeScale);

    // A canceled send aborts the socket.
    private async ValueTask SendAsync(WebSocket socket, ReadOnlyMemory<byte> message, WebSocketMessageType type, CancellationTokenSource viewing)
    {
        viewing.CancelAfter(SendTimeout);
        await socket.SendAsync(message, type, endOfMessage: true, viewing.Token);
        viewing.CancelAfter(Timeout.InfiniteTimeSpan);
    }

    /// <summary>
    /// Waits until the browser leaves and then ends the viewing. It must run all the time, because the answers to pings are
    /// only read while a message is awaited.
    /// </summary>
    private static async Task ReceiveUntilClosedAsync(WebSocket socket, CancellationTokenSource viewing, CancellationToken cancellationToken)
    {
        var buffer = new byte[16];
        try
        {
            while ((await socket.ReceiveAsync(buffer.AsMemory(), cancellationToken)).MessageType != WebSocketMessageType.Close)
            {
                // The browser has nothing to say.
            }
        }
        catch (Exception exception) when (exception is OperationCanceledException or WebSocketException)
        {
            // The connection is lost, or the end was not confirmed in time.
        }

        await viewing.CancelAsync();
    }

    private static async Task CloseAsync(WebSocket socket, WebSocketCloseStatus status, string? reason, CancellationToken cancellationToken)
    {
        try
        {
            await socket.CloseOutputAsync(status, reason, cancellationToken);
        }
        catch (Exception exception) when (exception is OperationCanceledException or WebSocketException)
        {
            // The connection is lost.
        }
    }

    private static string Shorten(string reason)
    {
        Span<byte> buffer = stackalloc byte[MaximumReasonSize];
        Utf8.FromUtf16(reason, buffer, out _, out var length);
        return Encoding.UTF8.GetString(buffer[..length]);
    }
}
