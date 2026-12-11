namespace Namotion.Devices.UniFi.Client;

/// <summary>
/// Lets only GET requests through, so the read-only integration cannot change the console even when a generated
/// builder for a modifying endpoint is called, never requests the details of a Wi-Fi network, which contain its
/// passphrase, and fails a redirect answer, which the generated client would otherwise treat as an empty success.
/// Reads every response body completely before returning it, within the token the caller passes, and fails a body
/// larger than <see cref="MaxBodySize"/> with a <see cref="UniFiResponseException"/>.
/// </summary>
internal sealed class GetOnlyHandler(HttpMessageHandler innerHandler) : DelegatingHandler(innerHandler)
{
    /// <summary>The size in bytes of the largest response body that is read.</summary>
    internal const int MaxBodySize = 32 * 1024 * 1024;

    private const string WifiBroadcastsSegment = "/wifi/broadcasts/";

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.Method != HttpMethod.Get)
        {
            throw new ReadOnlyViolationException($"The UniFi integration is read-only and does not send {request.Method} requests.");
        }

        if (IsWifiBroadcastDetail(request.RequestUri!))
        {
            throw new ReadOnlyViolationException("The UniFi integration never requests the details of a Wi-Fi network: that endpoint returns Wi-Fi passphrases.");
        }

        return SendCoreAsync(request, cancellationToken);
    }

    /// <returns>Whether the path has a segment after <c>wifi/broadcasts/</c>, as <c>/v1/sites/{id}/wifi/broadcasts/{id}</c> has.</returns>
    private static bool IsWifiBroadcastDetail(Uri uri)
    {
        var path = uri.AbsolutePath;
        var index = path.IndexOf(WifiBroadcastsSegment, StringComparison.OrdinalIgnoreCase);
        return index >= 0 && path.AsSpan(index + WifiBroadcastsSegment.Length).TrimStart('/').Length > 0;
    }

    private static string GetEndpoint(Uri uri)
    {
        const string marker = "/v1/";
        var index = uri.AbsolutePath.IndexOf(marker, StringComparison.Ordinal);
        return index < 0 ? uri.AbsolutePath : uri.AbsolutePath[(index + marker.Length)..];
    }

    private async Task<HttpResponseMessage> SendCoreAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var response = await base.SendAsync(request, cancellationToken);
        if ((int)response.StatusCode is >= 300 and < 400)
        {
            var statusCode = (int)response.StatusCode;
            response.Dispose();
            throw new UniFiResponseException(GetEndpoint(request.RequestUri!), statusCode, null);
        }

        // HttpClient bounds a body read as a stream (ResponseHeadersRead) by nothing but the caller's token; its
        // timeout covers this call, so buffering here keeps a stalled body within the request timeout.
        try
        {
            await response.Content.LoadIntoBufferAsync(MaxBodySize, cancellationToken);
        }
        catch (HttpRequestException exception) when (exception.HttpRequestError == HttpRequestError.ConfigurationLimitExceeded)
        {
            response.Dispose();
            throw new UniFiResponseException(GetEndpoint(request.RequestUri!), null, null, exception,
                $"The body is larger than {MaxBodySize / (1024 * 1024)} MB.");
        }
        catch
        {
            response.Dispose();
            throw;
        }

        return response;
    }
}

/// <summary>
/// A request other than GET, or one for a blocked endpoint, was attempted: a programming error, not a failure of the console.
/// </summary>
internal sealed class ReadOnlyViolationException(string message) : InvalidOperationException(message);
