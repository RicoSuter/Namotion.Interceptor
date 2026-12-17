using System.Net.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Kiota.Abstractions.Authentication;
using Microsoft.Kiota.Http.HttpClientLibrary;
using Namotion.Devices.Networking;
using Namotion.Devices.UniFi.Client.Errors;
using Namotion.Devices.UniFi.Client.Generated;
using Namotion.Devices.UniFi.Client.Generated.Models;
using Namotion.Devices.UniFi.Client.Internal;

namespace Namotion.Devices.UniFi.Client;

/// <summary>
/// A read-only connection to the Network API of a UniFi console: the generated client of the official API, and the
/// few reads of the internal API, over a handler that pins the console's key, sends only GET requests, follows no
/// redirect and authenticates with the API key.
/// </summary>
internal sealed class UniFiConnection : IDisposable
{
    private const int PageSize = 200;
    internal const int MaxPageCount = 1000;
    internal const string ApiKeyHeader = "X-API-Key";
    private const string OfficialApiPath = "/integration";
    private const string InternalApiPath = "/api";
    private static readonly TimeSpan DefaultRequestTimeout = TimeSpan.FromSeconds(15);

    private readonly HttpClient _httpClient;
    private readonly PinnedCertificateValidator _certificateValidator;
    private readonly HttpClientRequestAdapter _adapter;

    internal UniFiConnection(
        HttpMessageHandler innerHandler,
        string hostAddress,
        string apiKey,
        ILogger logger,
        PinnedCertificateValidator? certificateValidator = null,
        TimeSpan? requestTimeout = null)
    {
        Logger = logger;
        var networkUrl = CreateNetworkUrl(hostAddress);
        _certificateValidator = certificateValidator ?? new PinnedCertificateValidator(null);
        _httpClient = new HttpClient(new GetOnlyHandler(innerHandler)) { Timeout = requestTimeout ?? DefaultRequestTimeout };

        var authenticationProvider = new ApiKeyAuthenticationProvider(apiKey, ApiKeyHeader, ApiKeyAuthenticationProvider.KeyLocation.Header);
        _adapter = new HttpClientRequestAdapter(authenticationProvider, httpClient: _httpClient)
        {
            BaseUrl = networkUrl + OfficialApiPath
        };
        Api = new UniFiApiClient(_adapter);
        ApiUrl = networkUrl + OfficialApiPath + "/v1";
        Internal = new UniFiInternalApi(_httpClient, networkUrl + InternalApiPath, apiKey, _certificateValidator, logger);
    }

    internal UniFiApiClient Api { get; }

    /// <summary>
    /// The URL below which the version 1 endpoints of the official API are, without a trailing slash.
    /// </summary>
    // The requests of a poll create their builders from a URL below it: a builder reached through Api expands its URL
    // template on every request, which allocates a string per character.
    internal string ApiUrl { get; }

    /// <summary>The adapter of <see cref="Api"/>, for a builder created from a URL below <see cref="ApiUrl"/>.</summary>
    internal HttpClientRequestAdapter Adapter => _adapter;

    /// <summary>The few reads of the internal API, over the same handler.</summary>
    internal UniFiInternalApi Internal { get; }

    internal ILogger Logger { get; }

    /// <summary>
    /// The certificate the console presented at the last handshake, null before the first.
    /// </summary>
    internal CertificateInfo? PresentedCertificate => _certificateValidator.Presented;

    /// <summary>
    /// The key every handshake of this connection must present: the configured pin, or the key of the first
    /// handshake when none was configured; null before that handshake.
    /// </summary>
    internal string? TrustedPublicKeyPin => _certificateValidator.TrustedPin;

    internal static UniFiConnection Create(UniFiConnectionOptions options, ILogger logger)
    {
        var certificateValidator = new PinnedCertificateValidator(options.PublicKeyPin);
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            MaxConnectionsPerServer = 4,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            SslOptions = new SslClientAuthenticationOptions { RemoteCertificateValidationCallback = certificateValidator.Validate }
        };

        return new UniFiConnection(handler, options.HostAddress, options.ApiKey, logger, certificateValidator);
    }

    internal async Task<string?> GetApplicationVersionAsync(CancellationToken cancellationToken)
    {
        var info = await SendAsync("info", token => Api.V1.Info.GetAsync(cancellationToken: token), cancellationToken);
        return info?.ApplicationVersion;
    }

    internal Task<IReadOnlyList<SiteOverview>> GetSitesAsync(CancellationToken cancellationToken) =>
        ReadAllPagesAsync<SiteOverview>("sites", async (offset, limit, token) =>
        {
            var page = await Api.V1.Sites.GetAsync(configuration =>
            {
                configuration.QueryParameters.Offset = offset;
                configuration.QueryParameters.Limit = limit;
            }, token);
            return page is null ? null : (page.Data ?? [], page.Offset, page.TotalCount);
        }, cancellationToken);

    /// <summary>
    /// Reads a list endpoint page by page until <c>totalCount</c> items were read or a page comes back empty; without a
    /// <c>totalCount</c> it continues while pages are full.
    /// </summary>
    /// <exception cref="UniFiResponseException">
    /// A page reports another offset than the one requested, or the list does not end within
    /// <see cref="MaxPageCount"/> pages.
    /// </exception>
    internal async Task<IReadOnlyList<T>> ReadAllPagesAsync<T>(
        string endpoint,
        Func<int, int, CancellationToken, Task<(IReadOnlyList<T> Items, long? Offset, long? TotalCount)?>> readPage,
        CancellationToken cancellationToken)
    {
        var result = new List<T>();
        for (var pageCount = 0; pageCount < MaxPageCount; pageCount++)
        {
            var offset = result.Count;
            var page = await SendAsync(endpoint, token => readPage(offset, PageSize, token), cancellationToken)
                ?? throw new UniFiResponseException(endpoint, null, null);

            if (page.Offset is { } reportedOffset && reportedOffset != offset)
            {
                throw new UniFiResponseException(endpoint, null, null,
                    detail: $"The console returned the page at offset {reportedOffset} when asked for offset {offset}.");
            }

            if (page.Items.Count == 0)
            {
                return result;
            }

            result.AddRange(page.Items);
            var isComplete = page.TotalCount is { } totalCount ? result.Count >= totalCount : page.Items.Count < PageSize;
            if (isComplete)
            {
                return result;
            }
        }

        throw new UniFiResponseException(endpoint, null, null, detail: $"The list does not end within {MaxPageCount} pages.");
    }

    /// <summary>
    /// Sends one request and maps its failures to a <see cref="UniFiException"/>.
    /// </summary>
    internal async Task<T> SendAsync<T>(string endpoint, Func<CancellationToken, Task<T>> request, CancellationToken cancellationToken)
    {
        try
        {
            return await request(cancellationToken);
        }
        catch (Exception exception) when (UniFiFailureTranslator.Translate(exception, endpoint, _certificateValidator.Rejected) is { } translated)
        {
            Logger.LogDebug(exception, "The UniFi request for '{Endpoint}' failed: {Failure}", endpoint, translated.Message);
            throw translated;
        }
    }

    public void Dispose()
    {
        _adapter.Dispose();
        _httpClient.Dispose();
    }

    /// <param name="hostAddress">
    /// A host name, IPv4 or IPv6 address (bracketed or not), optionally with a port. A zone id (%), user info, a path,
    /// a query and a fragment are not supported.
    /// </param>
    /// <returns>The URL of the Network application, below which the official and the internal API are.</returns>
    /// <exception cref="ArgumentException">
    /// The host address contains a zone id, user info, a path, a query or a fragment, or is not a valid host.
    /// </exception>
    internal static string CreateNetworkUrl(string hostAddress)
    {
        if (hostAddress.Contains('%', StringComparison.Ordinal))
        {
            throw new ArgumentException("The host address must not contain an IPv6 zone id.", nameof(hostAddress));
        }

        if (hostAddress.AsSpan().IndexOfAny("@/\\?#") >= 0)
        {
            throw new ArgumentException("The host address must not contain user info, a path, a query or a fragment.", nameof(hostAddress));
        }

        var isBareIpv6 = !hostAddress.StartsWith('[')
            && System.Net.IPAddress.TryParse(hostAddress, out var address)
            && address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6;
        var authority = isBareIpv6 ? $"[{hostAddress}]" : hostAddress;
        var networkUrl = $"https://{authority}/proxy/network";
        try
        {
            _ = new Uri(networkUrl);
        }
        catch (UriFormatException exception)
        {
            throw new ArgumentException("The host address is invalid.", nameof(hostAddress), exception);
        }

        return networkUrl;
    }
}
