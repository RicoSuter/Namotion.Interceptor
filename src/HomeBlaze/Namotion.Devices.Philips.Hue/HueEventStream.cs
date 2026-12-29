using System.Net.Sockets;
using System.Text.Json;
using HueApi.Models.Responses;
using Microsoft.Extensions.Logging;

namespace Namotion.Devices.Philips.Hue;

/// <summary>
/// Receives the live updates of a bridge over its event stream and reconnects by itself.
/// Runs as a managed task alongside the polling loop.
/// </summary>
internal sealed class HueEventStream(
    HueBridge bridge, Uri baseAddress, string appKey, TimeProvider timeProvider, ILogger logger)
{
    /// <summary>
    /// Creates a handler that finds a dead connection by TCP keep-alive: the event stream can be silent for hours, so
    /// without it a connection that was lost in the network looks like a bridge without changes.
    /// </summary>
    internal static SocketsHttpHandler CreateHandler() => new()
    {
        AllowAutoRedirect = false,
        ConnectTimeout = TimeSpan.FromSeconds(10),
        // Keep-alive does not probe while a request is unacknowledged, so a retry must not go out on an idle connection
        // that may be dead.
        PooledConnectionLifetime = TimeSpan.Zero,
        SslOptions = { RemoteCertificateValidationCallback = (_, _, _, _) => true },
        ConnectCallback = ConnectAsync
    };

    private static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);

            // Windows supports these options from version 1709.
            if (!OperatingSystem.IsWindows() || OperatingSystem.IsWindowsVersionAtLeast(10, 0, 16299))
            {
                socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, 30);
                socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, 10);
                socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount, 3);
            }

            await socket.ConnectAsync(context.DnsEndPoint, cancellationToken);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Keeps the event stream connected until it is canceled, with at most one attempt per retry interval.
    /// </summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        using var httpClient = new HttpClient(CreateHandler())
        {
            BaseAddress = baseAddress,
            // Also for the headers: it is not known whether a bridge sends them before its first event.
            Timeout = Timeout.InfiniteTimeSpan
        };
        httpClient.DefaultRequestHeaders.Add("hue-application-key", appKey);

        while (!cancellationToken.IsCancellationRequested)
        {
            var attemptTimestamp = timeProvider.GetTimestamp();
            Exception? failure = null;
            try
            {
                // Without an Accept header: with text/event-stream the bridge answers in another format.
                using var reader = new StreamReader(await httpClient.GetStreamAsync("eventstream/clip/v2", cancellationToken));

                var isReconnect = bridge.EventStreamStatusMessage is not null;
                SetState(isConnected: true, null);
                if (isReconnect)
                {
                    bridge.RequestPoll();
                }

                while (await reader.ReadLineAsync(cancellationToken) is { } line)
                {
                    ApplyEvents(line);
                }
            }
            catch (Exception exception)
            {
                failure = exception;
            }

            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            // The message of a connect timeout is in its inner exception.
            var message = (failure?.InnerException as TimeoutException ?? failure)?.Message ?? "The bridge closed the event stream.";
            logger.Log(
                message != bridge.EventStreamStatusMessage ? LogLevel.Warning : LogLevel.Debug,
                failure, "The event stream of the Hue bridge is not connected: {Reason}", message);
            SetState(isConnected: false, message);

            var delay = bridge.EffectiveRetryInterval - timeProvider.GetElapsedTime(attemptTimestamp);
            if (delay > TimeSpan.Zero)
            {
                await Task.Delay(delay, timeProvider, cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }

        SetState(isConnected: false, null);
    }

    private void ApplyEvents(string line)
    {
        try
        {
            bridge.ApplyEvents(JsonSerializer.Deserialize<List<EventStreamResponse>>(line) ?? []);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "An event of the Hue bridge could not be applied.");
        }
    }

    private void SetState(bool isConnected, string? message)
    {
        bridge.IsEventStreamConnected = isConnected;
        bridge.EventStreamStatusMessage = message;
    }
}
