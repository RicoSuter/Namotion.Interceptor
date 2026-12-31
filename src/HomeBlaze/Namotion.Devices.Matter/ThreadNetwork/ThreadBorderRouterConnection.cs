using Namotion.Devices.Matter.Runtime;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using Namotion.Matter.Server;

namespace Namotion.Devices.Matter.ThreadNetwork;

/// <summary>Sends requests to an OpenThread Border Router over HTTP or a Unix socket.</summary>
internal sealed class ThreadBorderRouterConnection : IDisposable
{
    /// <summary>How long one request may take.</summary>
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(10);

    private const int MaxAnswerSize = 16 * 1024;

    // Shorter than the interval between two checks.
    private static readonly TimeSpan PooledConnectionIdleTimeout = TimeSpan.FromSeconds(15);

    private readonly TimeProvider _timeProvider;
    private readonly string? _socketPath;
    private readonly HttpClient _httpClient;

    /// <param name="url">A URL that <see cref="MatterServerUrl.TryParseThreadBorderRouter"/> accepted.</param>
    /// <param name="timeProvider">The clock of <see cref="RequestTimeout"/>.</param>
    public ThreadBorderRouterConnection(Uri url, TimeProvider timeProvider)
    {
        _timeProvider = timeProvider;
        _socketPath = MatterSocketUrl.TryGetPath(url, out var path) ? path : null;

        // No proxy and no redirects: the answers contain the network's keys and must come from the configured address only.
        // Idle connections close before the next check, so a restarted border router never meets a stale connection.
        var handler = new SocketsHttpHandler
        {
            UseProxy = false,
            AllowAutoRedirect = false,
            UseCookies = false,
            PooledConnectionIdleTimeout = PooledConnectionIdleTimeout
        };
        if (_socketPath is { } socketPath)
        {
            handler.ConnectCallback = (_, cancellationToken) => ConnectAsync(socketPath, cancellationToken);
        }

        _httpClient = new HttpClient(handler)
        {
            BaseAddress = _socketPath is null ? url : new UriBuilder(Uri.UriSchemeHttp, "localhost").Uri,
            Timeout = Timeout.InfiniteTimeSpan,
            MaxResponseContentBufferSize = MaxAnswerSize
        };
    }

    /// <summary>Sends a request, with a JSON body if one is given, and reads the answer.</summary>
    /// <param name="method">The method.</param>
    /// <param name="path">The path without a leading slash.</param>
    /// <param name="accept">The media type to accept.</param>
    /// <param name="json">The JSON body, or null for none.</param>
    /// <param name="onlyIfAbsent">Whether to write only when there is nothing yet (<c>If-None-Match: *</c>).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="ThreadBorderRouterException">
    /// The border router could not be reached, its secure connection failed or it did not answer in time.
    /// </exception>
    public async Task<(HttpStatusCode Status, string Body)> SendAsync(
        HttpMethod method, string path, string accept, string? json, bool onlyIfAbsent, CancellationToken cancellationToken)
    {
        using var timeout = new CancellationTokenSource(RequestTimeout, _timeProvider);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        using var request = CreateRequest(method, path, accept, json, onlyIfAbsent);
        try
        {
            using var response = await _httpClient.SendAsync(request, linked.Token).ConfigureAwait(false);
            return (response.StatusCode, await response.Content.ReadAsStringAsync(linked.Token).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw CreateUnreachableException($"no answer within {RequestTimeout.TotalSeconds:0} seconds");
        }
        catch (HttpRequestException exception) when (exception.HttpRequestError == HttpRequestError.SecureConnectionError)
        {
            // Not the unreachable message: its advice about the container and the stick does not help here.
            throw new ThreadBorderRouterException(
                "The secure connection (TLS) to the Thread border router failed, for example because this host does not trust its " +
                "certificate, the certificate does not match the URL or the border router does not speak TLS. Check its certificate " +
                "and the URL.");
        }
        catch (HttpRequestException exception)
        {
            throw CreateUnreachableException(GetReason(exception, _socketPath));
        }
    }

    public void Dispose() => _httpClient.Dispose();

    private static HttpRequestMessage CreateRequest(HttpMethod method, string path, string accept, string? json, bool onlyIfAbsent)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(accept));
        if (json is not null)
        {
            request.Content = new ByteArrayContent(Encoding.UTF8.GetBytes(json));
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        }

        if (onlyIfAbsent)
        {
            request.Headers.IfNoneMatch.Add(EntityTagHeaderValue.Any);
        }

        return request;
    }

    private static async ValueTask<Stream> ConnectAsync(string socketPath, CancellationToken cancellationToken)
    {
        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            await socket.ConnectAsync(new UnixDomainSocketEndPoint(socketPath), cancellationToken).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private static ThreadBorderRouterException CreateUnreachableException(string reason) => new(
        $"The Thread border router cannot be reached ({reason}). Check that its container is running, that the Thread stick " +
        "is plugged in and that the stick has Thread firmware (OpenThread RCP), which HomeBlaze cannot check itself.");

    /// <summary>Gets why a request failed, in words that cannot quote an answer.</summary>
    internal static string GetReason(HttpRequestException exception, string? socketPath)
    {
        if (socketPath is not null && UnixSockets.IsMissing(exception))
        {
            return $"the socket {socketPath} does not exist";
        }

        // Only a socket error's own text is shown; any other message could quote the answer.
        return exception.GetBaseException() is SocketException socketException ? socketException.Message : "it did not answer as expected";
    }
}
