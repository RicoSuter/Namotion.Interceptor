using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace HomeBlaze.Virtual.Http;

/// <summary>Reads the JSON behind a URL, within limits that keep a source from blocking or filling the process.</summary>
/// <param name="client">A client of <see cref="CreateClient"/>; the timeout of the reader replaces its own.</param>
/// <param name="timeProvider">The time that the timeout is measured with.</param>
internal sealed class HttpSourceReader(HttpClient client, TimeProvider timeProvider)
{
    private const int MaximumBytes = 1_048_576;
    private const string NoJsonMessage = "The answer is not JSON.";
    private const string NoAnswerMessage = "No answer within 10 seconds.";

    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(10);
    private static readonly SocketsHttpHandler SharedHandler = CreateHandler();

    /// <summary>Creates a client for a reader. All clients share their connections.</summary>
    public static HttpClient CreateClient() => new(SharedHandler, disposeHandler: false) { Timeout = Timeout.InfiniteTimeSpan };

    // No redirects, proxy and cookies, so that a request and the secrets in its URL go to the configured host only. The
    // limit for connecting also ends an attempt that goes on after its request has given up.
    internal static SocketsHttpHandler CreateHandler() => new()
    {
        AllowAutoRedirect = false,
        UseProxy = false,
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.All,
        ConnectTimeout = RequestTimeout,
        PooledConnectionLifetime = TimeSpan.FromMinutes(2)
    };

    /// <summary>Reads the URL once. The caller disposes the document.</summary>
    /// <exception cref="HttpSourceException">
    /// The URL gave no JSON within the limits, or the read failed unexpectedly; the message tells the user why.
    /// </exception>
    /// <exception cref="OperationCanceledException">The caller canceled, which is no failure of the source.</exception>
    public async Task<JsonDocument> ReadAsync(Uri url, CancellationToken cancellationToken)
    {
        using var timeout = new CancellationTokenSource(RequestTimeout, timeProvider);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);

        try
        {
            using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellation.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw new HttpSourceException(DescribeStatus(url, response));
            }

            await BufferAsync(response.Content, cancellation.Token).ConfigureAwait(false);
            return Parse(response.Content);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            // Either the timeout or the limit for connecting of the handler, which lasts as long.
            throw new HttpSourceException(NoAnswerMessage, exception);
        }
        catch (HttpRequestException exception)
        {
            throw new HttpSourceException(DescribeFailure(exception), exception);
        }
        catch (Exception exception) when (exception is not (HttpSourceException or OperationCanceledException))
        {
            throw HttpSourceException.Unexpected(exception);
        }
    }

    private static async Task BufferAsync(HttpContent content, CancellationToken cancellationToken)
    {
        try
        {
            await content.LoadIntoBufferAsync(MaximumBytes, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException exception) when (exception.HttpRequestError == HttpRequestError.ConfigurationLimitExceeded)
        {
            throw new HttpSourceException("The answer is larger than 1 MB.", exception);
        }
        catch (Exception exception) when (exception is InvalidDataException or InvalidOperationException)
        {
            // The content is not compressed as its header says; only Brotli throws the second one.
            throw new HttpSourceException(NoJsonMessage, exception);
        }
    }

    // The content is in the buffer already, so this does not wait.
    private static JsonDocument Parse(HttpContent content)
    {
        using var stream = content.ReadAsStream();
        if (stream.Length == 0)
        {
            throw new HttpSourceException("The answer is empty.");
        }

        try
        {
            return JsonDocument.Parse(stream);
        }
        catch (JsonException exception)
        {
            throw new HttpSourceException(NoJsonMessage, exception);
        }
    }

    private static string DescribeStatus(Uri url, HttpResponseMessage response)
    {
        var statusCode = (int)response.StatusCode;
        if (statusCode is >= 300 and < 400 &&
            response.Headers.Location is { } location &&
            Uri.TryCreate(url, location, out var target) &&
            target.Scheme is "http" or "https")
        {
            // Never the target itself: a relative target repeats the host and path of the source, which can hold a secret.
            return $"The server answered {statusCode}, a redirect to {DescribeTarget(url, target)}, which is not followed.";
        }

        return $"The server answered {statusCode}.";
    }

    private static string DescribeTarget(Uri url, Uri target)
    {
        if (!string.Equals(url.IdnHost, target.IdnHost, StringComparison.OrdinalIgnoreCase))
        {
            return "another host";
        }

        if (url.Scheme != target.Scheme)
        {
            return $"{target.Scheme} on the same host";
        }

        return url.Port != target.Port ? "another port on the same host" : "another path on the same host";
    }

    // Never the message of the exception, which names the host.
    private static string DescribeFailure(HttpRequestException exception) => exception.HttpRequestError switch
    {
        HttpRequestError.ConfigurationLimitExceeded => "The headers of the answer are too large.",
        HttpRequestError.NameResolutionError => "The connection failed, as the host name is unknown.",
        HttpRequestError.SecureConnectionError => "The connection failed, as it could not be secured.",
        HttpRequestError.ConnectionError when exception.InnerException is SocketException { SocketErrorCode: SocketError.ConnectionRefused } =>
            "The connection failed, as the server refused it.",
        _ => "The connection failed."
    };
}
