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
    private const string DataPrefix = "data:";

    private static readonly TimeSpan ResponseTimeout = TimeSpan.FromSeconds(20);

    /// <summary>
    /// Creates a handler that finds a dead connection by TCP keep-alive: the event stream can be silent for hours, so
    /// without it a connection that was lost in the network looks like a bridge without changes.
    /// </summary>
    internal static SocketsHttpHandler CreateHandler() => new()
    {
        AllowAutoRedirect = false,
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
            Timeout = Timeout.InfiniteTimeSpan
        };
        httpClient.DefaultRequestHeaders.Add("hue-application-key", appKey);
        httpClient.DefaultRequestHeaders.Accept.ParseAdd("text/event-stream");

        while (!cancellationToken.IsCancellationRequested)
        {
            var attemptTimestamp = timeProvider.GetTimestamp();
            Exception? failure = null;
            try
            {
                using var reader = new StreamReader(await OpenAsync(httpClient, cancellationToken));

                var isReconnect = bridge.EventStreamStatusMessage is not null;
                SetState(isConnected: true, null);
                if (isReconnect)
                {
                    bridge.RequestPoll();
                }

                while (await reader.ReadLineAsync(cancellationToken) is { } line)
                {
                    // The bridge sends each list of events as one line; the other lines hold no events.
                    if (line.StartsWith(DataPrefix, StringComparison.Ordinal))
                    {
                        ApplyEvents(line.AsSpan(DataPrefix.Length));
                    }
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

            var message = failure?.Message ?? "The bridge closed the event stream.";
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

    private async Task<Stream> OpenAsync(HttpClient httpClient, CancellationToken cancellationToken)
    {
        using var timeout = new CancellationTokenSource(ResponseTimeout, timeProvider);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        try
        {
            // The token ends only the wait for the headers, not the stream.
            return await httpClient.GetStreamAsync("eventstream/clip/v2", linked.Token);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            throw new TimeoutException(
                $"The bridge did not answer the request for the event stream within {ResponseTimeout.TotalSeconds} seconds.");
        }
    }

    private void ApplyEvents(ReadOnlySpan<char> data)
    {
        try
        {
            bridge.ApplyEvents(JsonSerializer.Deserialize<List<EventStreamResponse>>(data) ?? []);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Events of the Hue bridge could not be applied.");
        }
    }

    private void SetState(bool isConnected, string? message)
    {
        bridge.IsEventStreamConnected = isConnected;
        bridge.EventStreamStatusMessage = message;
    }
}
