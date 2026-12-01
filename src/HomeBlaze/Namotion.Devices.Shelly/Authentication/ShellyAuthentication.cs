using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace Namotion.Devices.Shelly.Authentication;

/// <summary>
/// Sends the requests to one host with one password. A change of either needs a new instance, so nonces and pauses never
/// carry over to another device or password.
/// </summary>
internal sealed class ShellyAuthentication(string? hostAddress, string? password, TimeProvider timeProvider)
{
    // Older firmware leaves the query out of its digest, so it would accept polls but reject commands.
    private static readonly Version MinimumFirmwareVersion = new(1, 0, 2);

    private readonly ShellyNoncePool _nonces = new(timeProvider);

    // Limits the failures of concurrent requests until the first one knows that the password is wrong. More than one at a
    // time, so that a stop does not wait for an answer that is slow or lost. Requests with an idle nonce never wait.
    private readonly SemaphoreSlim _challengeAnswers = new(3);

    public string? HostAddress { get; } = hostAddress;

    public bool HasPassword { get; } = !string.IsNullOrEmpty(password);

    /// <summary>Gets or sets the firmware version of the device, or <c>null</c> while it is not known.</summary>
    public Version? FirmwareVersion { get; set; }

    public ShellyAuthenticationPause HttpPause { get; } = new(timeProvider);

    /// <summary>
    /// Gets the pause of the WebSocket. It is separate, because a WebSocket that cannot authenticate must not hold back
    /// polls and commands that can.
    /// </summary>
    public ShellyAuthenticationPause WebSocketPause { get; } = new(timeProvider);

    public bool Matches(string? otherHostAddress, string? otherPassword) =>
        HostAddress == otherHostAddress && password == otherPassword;

    /// <summary>
    /// Sends a GET request to an endpoint that needs no authentication.
    /// </summary>
    public Task<HttpResponseMessage> SendOpenAsync(HttpClient openClient, string pathAndQuery, CancellationToken cancellationToken) =>
        SendOnceAsync(HasPassword ? ShellyHttpClient.WithPassword : openClient, CreateUri(pathAndQuery), null, false, cancellationToken);

    /// <summary>
    /// Sends a GET request that only reads. Without a password it uses the given client.
    /// </summary>
    /// <remarks>
    /// The path and query must not contain a comma, see <see cref="ShellyDigest.CreateHeaderParameter"/>.
    /// </remarks>
    /// <exception cref="ShellyAuthenticationException">The device did not execute the request.</exception>
    public Task<HttpResponseMessage> SendPollAsync(HttpClient openClient, string pathAndQuery, CancellationToken cancellationToken) =>
        SendAsync(HasPassword ? ShellyHttpClient.WithPassword : openClient, pathAndQuery, false, null, cancellationToken);

    /// <summary>
    /// Sends a GET request that changes the device. It is sent a second time only when the device answers 401 and so did
    /// not execute it, unless it is superseded by then. It is never repeated when its outcome is unknown, such as after a
    /// timeout.
    /// </summary>
    /// <remarks>
    /// The path and query must not contain a comma, see <see cref="ShellyDigest.CreateHeaderParameter"/>.
    /// </remarks>
    /// <exception cref="ShellyAuthenticationException">The device did not execute the command.</exception>
    public Task<HttpResponseMessage> SendCommandAsync(string pathAndQuery, Func<bool>? isSuperseded, CancellationToken cancellationToken) =>
        SendAsync(
            HasPassword ? ShellyHttpClient.WithPassword : ShellyHttpClient.ForOpenCommands,
            pathAndQuery, true, isSuperseded, cancellationToken);

    /// <summary>
    /// Creates the <c>auth</c> object that answers a WebSocket challenge.
    /// </summary>
    /// <exception cref="ShellyAuthenticationException">The password cannot be used at the moment.</exception>
    public JsonObject CreateWebSocketFrame(ShellyChallenge challenge)
    {
        ThrowIfFirmwareIsUnsupported();
        HttpPause.ThrowIfRejected();
        return ShellyDigest.CreateFrame(password!, challenge, RandomNumberGenerator.GetInt32(1, int.MaxValue));
    }

    private async Task<HttpResponseMessage> SendAsync(
        HttpClient client, string pathAndQuery, bool isCommand, Func<bool>? isSuperseded, CancellationToken cancellationToken)
    {
        var uri = CreateUri(pathAndQuery);
        if (!HasPassword)
        {
            var openResponse = await SendOnceAsync(client, uri, null, isCommand, cancellationToken);
            if (openResponse.StatusCode != HttpStatusCode.Unauthorized)
                return openResponse;

            openResponse.Dispose();
            throw new ShellyAuthenticationException(ShellyAuthenticationException.PasswordRequiredMessage);
        }

        if (HttpPause.TryEnter(isCommand, out var isProbe) is { } refusal)
            throw refusal;

        // A request has its nonce to itself while it runs. The device requires a higher count with every use of a nonce,
        // which concurrent requests on several connections could not guarantee, and waiting for each other would hold
        // back the stop of a cover. A nonce whose request failed is dropped, since that request can still arrive.
        var generation = _nonces.Generation;
        var nonce = _nonces.Rent();
        var response = await SendOnceAsync(client, uri, nonce, isCommand, cancellationToken);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            var challenge = ReadChallenge(response, isProbe);
            ThrowIfFirmwareIsUnsupported();
            nonce = _nonces.Create(challenge, generation);
            response = await AnswerChallengeAsync(client, uri, nonce, isCommand, isProbe, isSuperseded, cancellationToken);
        }

        var isThrottled = response.StatusCode == HttpStatusCode.TooManyRequests;
        if (!isThrottled)
            HttpPause.ReportAccepted(isProbe);

        // Also after a 429, which is an answer.
        if (nonce is not null)
            _nonces.Return(nonce);

        if (!isThrottled)
            return response;

        response.Dispose();
        throw HttpPause.Start(ShellyAuthenticationException.ThrottledMessage, isProbe, HttpStatusCode.TooManyRequests);
    }

    private async Task<HttpResponseMessage> AnswerChallengeAsync(
        HttpClient client, Uri uri, ShellyNonce nonce, bool isCommand, bool isProbe, Func<bool>? isSuperseded, CancellationToken cancellationToken)
    {
        await _challengeAnswers.WaitAsync(cancellationToken);
        try
        {
            // Both can have changed since the first request was sent.
            if (!isProbe)
                HttpPause.ThrowIfRejected();

            if (isSuperseded?.Invoke() == true)
                throw new ShellyAuthenticationException(ShellyAuthenticationException.SupersededMessage);

            var response = await SendOnceAsync(client, uri, nonce, isCommand, cancellationToken);
            if (response.StatusCode != HttpStatusCode.Unauthorized)
                return response;

            if (ReadChallenge(response, isProbe).IsStale)
                throw new ShellyAuthenticationException(ShellyAuthenticationException.StaleMessage);

            // Otherwise the probe could fail twice: with an idle nonce and with a new one.
            var refusal = HttpPause.Start(ShellyAuthenticationException.PasswordRejectedMessage, isProbe);
            _nonces.Clear();
            throw refusal;
        }
        finally
        {
            _challengeAnswers.Release();
        }
    }

    private async Task<HttpResponseMessage> SendOnceAsync(
        HttpClient client, Uri uri, ShellyNonce? nonce, bool isCommand, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        if (isCommand || nonce is not null)
        {
            // Without content, .NET silently sends the request again when the connection closes before the response, even
            // on a new connection. That could repeat a command that the device has executed, or a count, which the device
            // rejects like a wrong password. It never does so once it started to send content.
            request.Content = new ByteArrayContent([]);
        }

        if (nonce is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Digest", ShellyDigest.CreateHeaderParameter(
                password!, nonce.Challenge.Realm, nonce.Challenge.Nonce, ++nonce.UseCount,
                RandomNumberGenerator.GetHexString(16, lowercase: true), request.Method.Method, uri.PathAndQuery));
        }

        var response = await client.SendAsync(request, cancellationToken);
        if (HasPassword && (int)response.StatusCode is >= 300 and < 400)
        {
            response.Dispose();
            throw new ShellyAuthenticationException(ShellyAuthenticationException.RedirectedMessage, response.StatusCode);
        }

        return response;
    }

    /// <summary>
    /// Reads the challenge of a 401 response and disposes the response.
    /// </summary>
    private ShellyChallenge ReadChallenge(HttpResponseMessage response, bool isProbe)
    {
        using (response)
        {
            return response.Headers.WwwAuthenticate
                .Select(header => ShellyChallenge.ParseHeader(header.Scheme, header.Parameter))
                .FirstOrDefault(challenge => challenge is not null)
                ?? throw HttpPause.Start(ShellyAuthenticationException.UnsupportedChallengeMessage, isProbe);
        }
    }

    private void ThrowIfFirmwareIsUnsupported()
    {
        // The operator of Version takes null as older than any version.
        if (FirmwareVersion is { } version && version < MinimumFirmwareVersion)
            throw new ShellyAuthenticationException(ShellyAuthenticationException.UnsupportedFirmwareMessage);
    }

    private Uri CreateUri(string pathAndQuery) => new($"http://{HostAddress}{pathAndQuery}");
}
