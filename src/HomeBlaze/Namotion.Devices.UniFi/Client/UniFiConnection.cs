using System.Net.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Kiota.Abstractions.Authentication;
using Microsoft.Kiota.Http.HttpClientLibrary;
using Namotion.Devices.UniFi.Client.Generated;
using Namotion.Devices.UniFi.Client.Generated.Models;

namespace Namotion.Devices.UniFi.Client;

/// <summary>
/// A read-only connection to the official Network API of a UniFi console: the generated client over a handler that
/// pins the console's key, sends only GET requests, follows no redirect and authenticates with the API key.
/// </summary>
internal sealed class UniFiConnection : IDisposable
{
    internal const int PageSize = 200;

    private readonly HttpClient _httpClient;
    private readonly PinnedCertificateValidator _certificateValidator;
    private readonly ILogger _logger;
    private readonly HttpClientRequestAdapter _adapter;

    internal UniFiConnection(HttpMessageHandler innerHandler, string hostAddress, string apiKey, ILogger logger, PinnedCertificateValidator? certificateValidator = null)
    {
        _logger = logger;
        _certificateValidator = certificateValidator ?? new PinnedCertificateValidator(null);
        _httpClient = new HttpClient(new GetOnlyHandler(innerHandler)) { Timeout = TimeSpan.FromSeconds(15) };

        var authenticationProvider = new ApiKeyAuthenticationProvider(apiKey, "X-API-Key", ApiKeyAuthenticationProvider.KeyLocation.Header);
        _adapter = new HttpClientRequestAdapter(authenticationProvider, httpClient: _httpClient)
        {
            BaseUrl = CreateBaseUrl(hostAddress)
        };
        Api = new UniFiApiClient(_adapter);
    }

    internal UniFiApiClient Api { get; }

    internal ILogger Logger => _logger;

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
            return page is null ? null : (page.Data ?? [], page.TotalCount);
        }, cancellationToken);

    /// <summary>
    /// Reads a list endpoint page by page until <c>totalCount</c> items were read or a page comes back empty; without a <c>totalCount</c> it continues while pages are full.
    /// </summary>
    internal async Task<IReadOnlyList<T>> ReadAllPagesAsync<T>(
        string endpoint,
        Func<int, int, CancellationToken, Task<(IReadOnlyList<T> Items, long? TotalCount)?>> readPage,
        CancellationToken cancellationToken)
    {
        var result = new List<T>();
        while (true)
        {
            var offset = result.Count;
            var page = await SendAsync(endpoint, token => readPage(offset, PageSize, token), cancellationToken)
                ?? throw new UniFiResponseException(endpoint, null, null);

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
            _logger.LogDebug(exception, "The UniFi request for '{Endpoint}' failed: {Failure}", endpoint, translated.Message);
            throw translated;
        }
    }

    public void Dispose()
    {
        _adapter.Dispose();
        _httpClient.Dispose();
    }

    /// <param name="hostAddress">A host name, IPv4 or IPv6 address (bracketed or not), optionally with a port. A zone id (%) is not supported.</param>
    /// <exception cref="ArgumentException">The host address contains a zone id or is not a valid host.</exception>
    internal static string CreateBaseUrl(string hostAddress)
    {
        if (hostAddress.Contains('%', StringComparison.Ordinal))
        {
            throw new ArgumentException("The host address must not contain an IPv6 zone id.", nameof(hostAddress));
        }

        var isBareIpv6 = !hostAddress.StartsWith('[')
            && System.Net.IPAddress.TryParse(hostAddress, out var address)
            && address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6;
        var authority = isBareIpv6 ? $"[{hostAddress}]" : hostAddress;
        var baseUrl = $"https://{authority}/proxy/network/integration";
        try
        {
            _ = new Uri(baseUrl);
        }
        catch (UriFormatException exception)
        {
            throw new ArgumentException("The host address is invalid.", nameof(hostAddress), exception);
        }

        return baseUrl;
    }
}
