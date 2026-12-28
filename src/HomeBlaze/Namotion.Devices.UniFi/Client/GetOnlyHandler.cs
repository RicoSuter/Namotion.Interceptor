using Namotion.Devices.UniFi.Client.Errors;

namespace Namotion.Devices.UniFi.Client;

/// <summary>
/// Lets only GET requests through, so the read-only integration cannot change the console even when a generated
/// builder for a modifying endpoint is called, never requests the details of a Wi-Fi network, which contain its
/// passphrase, and fails a redirect answer, which the generated client would otherwise treat as an empty success.
/// Reads every response body completely before returning it, within the token the caller passes, and fails a body
/// larger than <see cref="MaxBodySize"/> with a <see cref="UniFiResponseException"/>. A request with
/// <see cref="IsBodyStreamed"/> gets its body unread instead: the caller opens it with <see cref="OpenBodyAsync"/> and
/// reads it within its own timeout.
/// </summary>
internal sealed class GetOnlyHandler(HttpMessageHandler innerHandler) : DelegatingHandler(innerHandler)
{
    /// <summary>The size in bytes of the largest response body that is read.</summary>
    internal const int MaxBodySize = 32 * 1024 * 1024;

    /// <summary>
    /// Set on a request whose body the caller opens with <see cref="OpenBodyAsync"/>, so the handler does not buffer it.
    /// </summary>
    internal static readonly HttpRequestOptionsKey<bool> IsBodyStreamed = new(nameof(IsBodyStreamed));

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

    /// <summary>
    /// Opens the body of a response to a request with <see cref="IsBodyStreamed"/>. Reading past <see cref="MaxBodySize"/>
    /// fails with a <see cref="UniFiResponseException"/>; the caller bounds the time the read takes.
    /// </summary>
    /// <exception cref="UniFiResponseException">The response states a length larger than <see cref="MaxBodySize"/>.</exception>
    internal static async Task<Stream> OpenBodyAsync(HttpResponseMessage response, string endpoint, CancellationToken cancellationToken)
    {
        if (response.Content.Headers.ContentLength > MaxBodySize)
        {
            throw CreateOversizedException(endpoint, null);
        }

        var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        return new BoundedReadStream(stream, MaxBodySize, () => CreateOversizedException(endpoint, null));
    }

    private static UniFiResponseException CreateOversizedException(string endpoint, Exception? innerException) =>
        new(endpoint, null, null, innerException, $"The body is larger than {MaxBodySize / (1024 * 1024)} MB.");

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

        if (request.Options.TryGetValue(IsBodyStreamed, out var isBodyStreamed) && isBodyStreamed)
        {
            return response;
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
            throw CreateOversizedException(GetEndpoint(request.RequestUri!), exception);
        }
        catch
        {
            response.Dispose();
            throw;
        }

        return response;
    }
}
