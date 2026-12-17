using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.Logging;
using Namotion.Devices.Networking;
using Namotion.Devices.UniFi.Client.Errors;

namespace Namotion.Devices.UniFi.Client.Internal;

/// <summary>
/// Reads the lists of the internal API, <c>/proxy/network/api/s/{site}/...</c>, that add values the official API
/// lacks. A failed read is returned, not thrown, see <see cref="ReadAsync"/>.
/// </summary>
/// <param name="httpClient">The client of the connection, with its pinning, GET-only handler.</param>
/// <param name="baseUrl">The URL of the internal API, without a trailing slash.</param>
/// <param name="apiKey">The API key, sent with every request.</param>
/// <param name="certificateValidator">The certificate validator of the connection.</param>
/// <param name="logger">The logger of the connection.</param>
internal sealed class UniFiInternalApi(
    HttpClient httpClient,
    string baseUrl,
    string apiKey,
    PinnedCertificateValidator certificateValidator,
    ILogger logger)
{
    private const string DevicesEndpoint = "stat/device";
    private const string ClientsEndpoint = "stat/sta";

    // Read and written by the polling loop only.
    private bool _isDevicesFailing;
    private bool _isClientsFailing;

    /// <inheritdoc cref="ReadAsync"/>
    internal ValueTask<UniFiInternalRead<UniFiInternalDevice>> ReadDevicesAsync(string? siteReference, CancellationToken cancellationToken) =>
        ReadAsync(siteReference, DevicesEndpoint, UniFiInternalJsonContext.Default.UniFiInternalResponseUniFiInternalDevice, cancellationToken);

    /// <inheritdoc cref="ReadAsync"/>
    internal ValueTask<UniFiInternalRead<UniFiInternalClient>> ReadClientsAsync(string? siteReference, CancellationToken cancellationToken) =>
        ReadAsync(siteReference, ClientsEndpoint, UniFiInternalJsonContext.Default.UniFiInternalResponseUniFiInternalClient, cancellationToken);

    /// <summary>
    /// Logs the start and the end of a run of failures of each read, once. Called once per successful poll.
    /// </summary>
    internal void Report(Exception? devicesFailure, Exception? clientsFailure)
    {
        Report(ref _isDevicesFailing, DevicesEndpoint, devicesFailure);
        Report(ref _isClientsFailing, ClientsEndpoint, clientsFailure);
    }

    private void Report(ref bool isFailing, string endpoint, Exception? failure)
    {
        if (failure is not null)
        {
            if (!isFailing)
            {
                isFailing = true;
                logger.LogWarning(failure, "The UniFi internal API request for '{Endpoint}' failed; its values stay empty until it works again.", endpoint);
            }
            else
            {
                logger.LogDebug(failure, "The UniFi internal API request for '{Endpoint}' still fails.", endpoint);
            }
        }
        else if (isFailing)
        {
            isFailing = false;
            logger.LogInformation("The UniFi internal API request for '{Endpoint}' works again.", endpoint);
        }
    }

    /// <summary>
    /// Any failure, such as a failure status (including a rejected API key), a timeout, a body that cannot be parsed or
    /// one without success, is returned instead of thrown. Only a rejected certificate, as a
    /// <see cref="UniFiCertificateException"/>, and the cancellation of <paramref name="cancellationToken"/> propagate.
    /// </summary>
    private async ValueTask<UniFiInternalRead<T>> ReadAsync<T>(
        string? siteReference,
        string endpoint,
        JsonTypeInfo<UniFiInternalResponse<T>> typeInfo,
        CancellationToken cancellationToken)
        where T : class
    {
        // The reference is escaped as one path segment, but a dot segment would still address another path.
        if (siteReference is null or "" or "." or "..")
        {
            return new UniFiInternalRead<T>(null, new InvalidOperationException("The site has no usable internal reference, which the internal API needs."));
        }

        try
        {
            return new UniFiInternalRead<T>(await ReadListAsync(siteReference, endpoint, typeInfo, cancellationToken), null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (
            UniFiFailureTranslator.Translate(exception, endpoint, certificateValidator.Rejected) is UniFiCertificateException certificateException)
        {
            // The key concerns the whole connection, so it ends the connection as a rejection of any other request does.
            throw certificateException;
        }
        catch (Exception exception)
        {
            return new UniFiInternalRead<T>(null, exception);
        }
    }

    // The body is parsed into the declared fields only and never kept or logged: stat/device also carries device secrets.
    // It is parsed while it arrives rather than buffered first, as these lists are the largest bodies of a poll.
    private async Task<T?[]> ReadListAsync<T>(string siteReference, string endpoint, JsonTypeInfo<UniFiInternalResponse<T>> typeInfo, CancellationToken cancellationToken)
        where T : class
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/s/{Uri.EscapeDataString(siteReference)}/{endpoint}");
        request.Headers.Add(UniFiConnection.ApiKeyHeader, apiKey);
        request.Options.Set(GetOnlyHandler.IsBodyStreamed, true);

        // The client's timeout ends with the headers of a streamed body, so this one bounds the whole request. It starts
        // first, so the client reports its expiry as a plain cancellation, which the catch turns back into a timeout.
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(httpClient.Timeout);
        try
        {
            using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutSource.Token);
            if (!response.IsSuccessStatusCode)
            {
                throw new UniFiResponseException(endpoint, (int)response.StatusCode, null);
            }

            await using var stream = await GetOnlyHandler.OpenBodyAsync(response, endpoint, timeoutSource.Token);
            var body = await JsonSerializer.DeserializeAsync(stream, typeInfo, timeoutSource.Token);
            if (body?.Meta?.ResultCode != "ok" || body.Data is null)
            {
                throw new UniFiResponseException(endpoint, null, null, detail: "The response does not report success.");
            }

            return body.Data;
        }
        catch (OperationCanceledException exception) when (timeoutSource.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"The request did not complete within {httpClient.Timeout.TotalSeconds} s.", exception);
        }
    }
}
