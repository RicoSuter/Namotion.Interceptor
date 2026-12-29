using System.Net.Sockets;
using System.Text.Json;
using HueApi.Models.Responses;
using Microsoft.Extensions.Logging;

namespace Namotion.Devices.Philips.Hue;

/// <summary>
/// Receives the live updates of a bridge over its event stream and reconnects by itself.
/// Runs as a managed task alongside the polling loop.
/// </summary>
internal sealed class HueEventStream
{
    private const string Path = "eventstream/clip/v2";

    private readonly HueBridge _bridge;
    private readonly Uri _baseAddress;
    private readonly string _appKey;
    private readonly SemaphoreSlim _pollSignal;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger _logger;

    /// <param name="bridge">The bridge that gets the state of the event stream and its events.</param>
    /// <param name="baseAddress">The base address of the bridge.</param>
    /// <param name="appKey">The application key.</param>
    /// <param name="pollSignal">Released when the event stream is connected again, so that a poll gets what was missed.</param>
    /// <param name="timeProvider">The time provider for the reconnects.</param>
    /// <param name="logger">The logger.</param>
    public HueEventStream(
        HueBridge bridge, Uri baseAddress, string appKey, SemaphoreSlim pollSignal, TimeProvider timeProvider, ILogger logger)
    {
        _bridge = bridge;
        _baseAddress = baseAddress;
        _appKey = appKey;
        _pollSignal = pollSignal;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <summary>
    /// Creates a handler that finds a dead connection by TCP keep-alive: the event stream can be silent for hours, so
    /// without it a connection that was lost in the network looks like a bridge without changes.
    /// </summary>
    internal static SocketsHttpHandler CreateHandler()
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            ConnectTimeout = TimeSpan.FromSeconds(10),
            // Keep-alive does not probe while a request is unacknowledged, so a retry must not go out on an idle connection
            // that may be dead.
            PooledConnectionLifetime = TimeSpan.Zero,
            ConnectCallback = ConnectAsync
        };

        handler.SslOptions.RemoteCertificateValidationCallback = (_, _, _, _) => true;
        return handler;
    }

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

            await socket.ConnectAsync(context.DnsEndPoint, cancellationToken).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Keeps the event stream connected until it is canceled.
    /// </summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        using var httpClient = new HttpClient(CreateHandler())
        {
            BaseAddress = _baseAddress,
            // Also for the headers: it is not known whether a bridge sends them before its first event.
            Timeout = Timeout.InfiniteTimeSpan
        };
        httpClient.DefaultRequestHeaders.Add("hue-application-key", _appKey);

        var isReconnect = false;
        while (true)
        {
            long? connectedTimestamp = null;
            Exception? failure = null;
            try
            {
                // Without an Accept header: with text/event-stream the bridge answers in another format.
                using var response = await httpClient
                    .GetAsync(Path, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                    .ConfigureAwait(false);
                response.EnsureSuccessStatusCode();

                connectedTimestamp = _timeProvider.GetTimestamp();
                SetState(isConnected: true, null);
                if (isReconnect)
                {
                    RequestPoll();
                }

                await ApplyEventsAsync(response, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                failure = exception;
            }

            cancellationToken.ThrowIfCancellationRequested();

            var message = failure switch
            {
                null => "The bridge closed the event stream.",
                OperationCanceledException { InnerException: TimeoutException timeout } => timeout.Message,
                _ => failure.Message
            };

            SetState(isConnected: false, message);
            _logger.Log(
                connectedTimestamp is not null || !isReconnect ? LogLevel.Warning : LogLevel.Debug,
                failure, "The event stream of the Hue bridge is not connected: {Reason}", message);
            isReconnect = true;

            var retryInterval = _bridge.EffectiveRetryInterval;
            if (connectedTimestamp is not null && _timeProvider.GetElapsedTime(connectedTimestamp.Value) >= retryInterval)
            {
                continue;
            }

            await Task.Delay(retryInterval, _timeProvider, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task ApplyEventsAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var reader = new StreamReader(stream);
        while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
        {
            if (line.Length == 0)
            {
                continue;
            }

            try
            {
                if (JsonSerializer.Deserialize<List<EventStreamResponse>>(line) is { } events)
                {
                    _bridge.ApplyEvents(events);
                }
            }
            catch (Exception exception)
            {
                _logger.LogWarning(exception, "An event of the Hue bridge could not be applied.");
            }
        }
    }

    private void RequestPoll()
    {
        // Only this task releases the signal, so it cannot exceed its maximum in between.
        if (_pollSignal.CurrentCount == 0)
        {
            _pollSignal.Release();
        }
    }

    private void SetState(bool isConnected, string? message)
    {
        _bridge.IsEventStreamConnected = isConnected;
        _bridge.EventStreamStatusMessage = message;
    }
}
