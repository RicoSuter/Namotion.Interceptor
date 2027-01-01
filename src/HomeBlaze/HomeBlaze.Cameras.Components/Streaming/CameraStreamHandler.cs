using System.Buffers;
using System.Diagnostics;
using System.Net.WebSockets;
using System.Text;
using HomeBlaze.Cameras.Abstractions.Video;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace HomeBlaze.Cameras.Components.Streaming;

/// <summary>
/// Sends live video to one browser per request, see <see cref="CameraStreamEndpointRouteBuilderExtensions.MapCameraStreams(Microsoft.AspNetCore.Routing.IEndpointRouteBuilder)"/>.
/// </summary>
internal sealed class CameraStreamHandler
{
    private const int MaximumReasonLength = 300;

    /// <summary>The time without a message from the browser after which it is asked for a sign of life.</summary>
    public TimeSpan KeepAliveInterval { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>The time that the browser has to answer that.</summary>
    public TimeSpan KeepAliveTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>The time after which a message that cannot be sent ends the connection.</summary>
    public TimeSpan SendTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>The time that the browser has to confirm the end, which also delays a shutdown.</summary>
    public TimeSpan CloseTimeout { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>The time after which it is checked again, before the next picture is sent, that the user may still see the video.</summary>
    public TimeSpan AccessCheckInterval { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Sends the video at the requested path to a user who may see it, until it ends, the user may no longer see it, the
    /// browser leaves or the application stops.
    /// </summary>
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
        // Only for a request of the same origin, because it reads properties of the subjects on the path.
        else if (CameraStreamAccess.TryGetVideo(context) is not { } provider)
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
        try
        {
            status = await PlayAsync(socket, provider, request, () => CameraStreamAccess.TryGetVideo(context) == provider, viewing);
        }
        catch (Exception exception) when (exception is OperationCanceledException or WebSocketException)
        {
            // The browser left or is too slow, or the application stops.
            status = stopping.IsCancellationRequested ? WebSocketCloseStatus.EndpointUnavailable : WebSocketCloseStatus.NormalClosure;
        }
        finally
        {
            receiving.CancelAfter(CloseTimeout);
            await CloseAsync(socket, status, receiving.Token);
            await closed;
        }
    }

    /// <summary>
    /// Sends the video until it ends or <paramref name="canView"/> is false, or the reason when it cannot be opened or played.
    /// Returns the status to close with.
    /// </summary>
    private async Task<WebSocketCloseStatus> PlayAsync(
        WebSocket socket, IVideoStreamProvider provider, VideoStreamRequest request, Func<bool> canView, CancellationTokenSource viewing)
    {
        var checkedAt = Stopwatch.GetTimestamp();
        IVideoStream video;
        try
        {
            video = await provider.OpenVideoStreamAsync(request, viewing.Token);
        }
        catch (Exception exception)
        {
            // Whatever a provider throws after the browser left is of no interest.
            viewing.Token.ThrowIfCancellationRequested();
            if (!canView())
            {
                return WebSocketCloseStatus.PolicyViolation;
            }

            var reason = exception.Message.Length > MaximumReasonLength ? exception.Message[..MaximumReasonLength] + "…" : exception.Message;
            await SendAsync(socket, Encoding.UTF8.GetBytes(reason), WebSocketMessageType.Text, viewing);
            return WebSocketCloseStatus.InternalServerError;
        }

        await using (video)
        {
            var format = video.Format;
            if (!format.Codec.StartsWith("avc1.", StringComparison.Ordinal))
            {
                // Before the type, which a browser could take. Another attempt is of no use, and the status says so.
                await SendAsync(socket, "Only H.264 video can be played."u8.ToArray(), WebSocketMessageType.Text, viewing);
                return WebSocketCloseStatus.InvalidMessageType;
            }

            await SendAsync(socket, Encoding.ASCII.GetBytes($"video/mp4; codecs=\"{format.Codec}\""), WebSocketMessageType.Text, viewing);
            await SendAsync(socket, FragmentedMp4.CreateHeader(format.ParameterSets, format.Width, format.Height), WebSocketMessageType.Binary, viewing);

            // Used again for each picture, which the socket no longer reads once it is sent. A new array per picture and viewer
            // would be most of the garbage of live video.
            var fragment = new ArrayBufferWriter<byte>();
            VideoFrame? previous = null;
            var sequenceNumber = 0;
            var decodeTime = 0L;
            await foreach (var frame in video.ReadFramesAsync(viewing.Token))
            {
                if (Stopwatch.GetElapsedTime(checkedAt) >= AccessCheckInterval)
                {
                    if (!canView())
                    {
                        return WebSocketCloseStatus.PolicyViolation;
                    }

                    checkedAt = Stopwatch.GetTimestamp();
                }

                // Only the next picture tells how long one is shown. With a guess that is too short, a browser drops
                // everything until the next key frame.
                if (previous is not null)
                {
                    // At most a second, so that a lost connection leaves no gap in which the player would stop.
                    var duration = (int)Math.Clamp(GetTime(frame) - GetTime(previous), 1, FragmentedMp4.TimeScale);
                    fragment.ResetWrittenCount();
                    FragmentedMp4.WriteFragment(fragment, ++sequenceNumber, decodeTime, duration, previous.Units, previous.IsKeyFrame);
                    await SendAsync(socket, fragment.WrittenMemory, WebSocketMessageType.Binary, viewing);
                    decodeTime += duration;
                }

                previous = frame;
            }

            return WebSocketCloseStatus.NormalClosure;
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

    private static async Task CloseAsync(WebSocket socket, WebSocketCloseStatus status, CancellationToken cancellationToken)
    {
        try
        {
            await socket.CloseOutputAsync(status, null, cancellationToken);
        }
        catch (Exception exception) when (exception is OperationCanceledException or WebSocketException)
        {
            // The connection is lost.
        }
    }
}
