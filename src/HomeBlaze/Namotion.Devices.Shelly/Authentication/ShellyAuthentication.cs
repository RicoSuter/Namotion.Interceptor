using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace Namotion.Devices.Shelly.Authentication;

/// <summary>
/// Authenticates the requests to one host with one password. A change of either needs a new instance, so nonces and
/// pauses never carry over to another device or password.
/// </summary>
internal sealed class ShellyAuthentication(string? hostAddress, string? password, TimeProvider timeProvider)
{
    // Below the limits of the device (1 hour and 30,000 uses), because it can answer 429 instead of a new challenge
    // when a nonce has expired.
    private static readonly TimeSpan MaximumNonceAge = TimeSpan.FromMinutes(50);
    private const int MaximumNonceUses = 25_000;

    private readonly Lock _lock = new();
    private readonly Stack<NonceLease> _idleNonces = new();

    public string? HostAddress { get; } = hostAddress;

    public bool HasPassword { get; } = !string.IsNullOrEmpty(password);

    public ShellyAuthenticationPause HttpPause { get; } = new(timeProvider);

    /// <summary>
    /// Gets the pause of the WebSocket. It is separate, because a WebSocket that cannot authenticate must not hold back
    /// polls and commands that can.
    /// </summary>
    public ShellyAuthenticationPause WebSocketPause { get; } = new(timeProvider);

    public bool Matches(string? otherHostAddress, string? otherPassword) =>
        HostAddress == otherHostAddress && password == otherPassword;

    /// <summary>
    /// Sends a GET request. It is sent a second time only when the device answers 401 and so did not execute it. A
    /// failure of a command with an unknown outcome, such as a timeout, is never repeated.
    /// </summary>
    /// <remarks>
    /// The path and query must not contain a comma, see <see cref="ShellyDigest.CreateHeaderParameter"/>.
    /// </remarks>
    /// <exception cref="ShellyAuthenticationException">
    /// The device requires, rejects or limits authentication and did not execute the request.
    /// </exception>
    public async Task<HttpResponseMessage> SendAsync(
        HttpClient client, string pathAndQuery, bool isCommand, CancellationToken cancellationToken)
    {
        var uri = new Uri($"http://{HostAddress}{pathAndQuery}");
        if (!HasPassword)
        {
            var (openResponse, _) = await SendOnceAsync(client, uri, null, isCommand, cancellationToken);
            if (openResponse.StatusCode != HttpStatusCode.Unauthorized)
                return openResponse;

            openResponse.Dispose();
            throw new ShellyAuthenticationException(
                ShellyAuthenticationException.PasswordRequiredMessage, HttpStatusCode.Unauthorized);
        }

        HttpPause.ThrowIfActive(isCommand);

        // A request has its nonce to itself while it runs. The device requires a higher count with every use of a nonce,
        // which concurrent requests on several connections could not guarantee, and waiting for each other would hold
        // back the stop of a cover. A nonce whose request failed is dropped, since that request can still arrive.
        var nonce = RentNonce();
        var (response, isRedirected) = await SendOnceAsync(client, uri, nonce, isCommand, cancellationToken);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            var challenge = ReadChallenge(response, isRedirected);

            // A concurrent request can have found out that the password is wrong.
            HttpPause.ThrowIfActive(isCommand);

            nonce = new NonceLease(challenge, timeProvider.GetTimestamp());
            (response, isRedirected) = await SendOnceAsync(client, uri, nonce, isCommand, cancellationToken);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                throw ReadChallenge(response, isRedirected).IsStale
                    ? new ShellyAuthenticationException(ShellyAuthenticationException.StaleMessage, HttpStatusCode.Unauthorized)
                    : StartHttpPause(ShellyAuthenticationException.PasswordRejectedMessage, HttpStatusCode.Unauthorized);
            }
        }

        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            response.Dispose();
            throw StartHttpPause(ShellyAuthenticationException.ThrottledMessage, HttpStatusCode.TooManyRequests);
        }

        HttpPause.ReportAccepted();
        if (nonce is not null && !isRedirected)
            ReturnNonce(nonce);

        return response;
    }

    /// <summary>
    /// Creates the <c>auth</c> object that answers a WebSocket challenge.
    /// </summary>
    public JsonObject CreateWebSocketFrame(ShellyChallenge challenge) =>
        ShellyDigest.CreateFrame(password!, challenge, RandomNumberGenerator.GetInt32(1, int.MaxValue));

    private async Task<(HttpResponseMessage Response, bool IsRedirected)> SendOnceAsync(
        HttpClient client, Uri uri, NonceLease? nonce, bool isCommand, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        if (isCommand)
        {
            // Without content, .NET silently sends the request again when a pooled connection closes before the response,
            // also when the device has already executed it. It never does so once it started to send content.
            request.Content = new ByteArrayContent([]);
        }

        if (nonce is not null)
        {
            // The handler removes this header before it follows a redirect.
            request.Headers.Authorization = new AuthenticationHeaderValue("Digest", ShellyDigest.CreateHeaderParameter(
                password!, nonce.Challenge.Realm, nonce.Challenge.Nonce, ++nonce.UseCount,
                RandomNumberGenerator.GetHexString(16, lowercase: true), request.Method.Method, uri.PathAndQuery));
        }

        var response = await client.SendAsync(request, cancellationToken);

        // The handler sets the URI of the request to the one it was redirected to.
        return (response, request.RequestUri != uri);
    }

    /// <summary>
    /// Reads the challenge of a 401 response and disposes the response.
    /// </summary>
    private ShellyChallenge ReadChallenge(HttpResponseMessage response, bool isRedirected)
    {
        using (response)
        {
            if (isRedirected)
                throw StartHttpPause(ShellyAuthenticationException.RedirectedMessage, HttpStatusCode.Unauthorized);

            return response.Headers.WwwAuthenticate
                .Select(header => ShellyChallenge.ParseHeader(header.Scheme, header.Parameter))
                .FirstOrDefault(challenge => challenge is not null)
                ?? throw StartHttpPause(ShellyAuthenticationException.UnsupportedChallengeMessage, HttpStatusCode.Unauthorized);
        }
    }

    private ShellyAuthenticationException StartHttpPause(string message, HttpStatusCode statusCode) =>
        HttpPause.Start(new ShellyAuthenticationException(message, statusCode));

    private NonceLease? RentNonce()
    {
        lock (_lock)
        {
            while (_idleNonces.TryPop(out var nonce))
            {
                if (nonce.UseCount < MaximumNonceUses && timeProvider.GetElapsedTime(nonce.IssuedTimestamp) < MaximumNonceAge)
                    return nonce;
            }

            return null;
        }
    }

    private void ReturnNonce(NonceLease nonce)
    {
        lock (_lock)
        {
            _idleNonces.Push(nonce);
        }
    }

    private sealed class NonceLease(ShellyChallenge challenge, long issuedTimestamp)
    {
        public ShellyChallenge Challenge { get; } = challenge;

        public long IssuedTimestamp { get; } = issuedTimestamp;

        public int UseCount { get; set; }
    }
}
