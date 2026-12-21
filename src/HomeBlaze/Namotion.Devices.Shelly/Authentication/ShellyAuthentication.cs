using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace Namotion.Devices.Shelly.Authentication;

/// <summary>
/// Sends the requests to one host with one password. A change of either needs a new instance, so nonces never carry over
/// to another device or password.
/// </summary>
/// <remarks>
/// The path and query of a request must not contain a comma, see <see cref="ShellyDigest.CreateHeaderParameter"/>.
/// </remarks>
internal sealed class ShellyAuthentication
{
    // Older firmware leaves the query out of its digest, so it would accept polls but reject commands.
    private static readonly Version MinimumFirmwareVersion = new(1, 0, 2);

    private readonly string? _password;
    private readonly ShellyNoncePool _nonces;

    // Enough for a device to reject a wrong password. A stop is sent after it, even if the answer of another one is lost.
    internal TimeSpan MaximumStopDelay { get; init; } = TimeSpan.FromSeconds(1);

    // Limit the failures of concurrent requests until the first one knows that the password is wrong. Requests with an idle
    // nonce never wait, and a stop only waits for another one.
    private readonly SemaphoreSlim _challengeAnswers = new(2, 2);
    private readonly SemaphoreSlim _stopChallengeAnswers = new(1, 1);

    public ShellyAuthentication(string? hostAddress, string? password, TimeProvider timeProvider, HttpClient? client = null)
    {
        HostAddress = hostAddress;
        HasPassword = !string.IsNullOrEmpty(password);
        Client = client ?? (HasPassword ? ShellyHttpClient.WithPassword : ShellyHttpClient.WithoutPassword);
        HttpPause = new ShellyAuthenticationPause(timeProvider);
        WebSocketPause = new ShellyAuthenticationPause(timeProvider);
        _password = password;
        _nonces = new ShellyNoncePool(timeProvider);
    }

    public string? HostAddress { get; }

    public bool HasPassword { get; }

    /// <summary>Gets the client for everything except polls without a password.</summary>
    public HttpClient Client { get; }

    /// <summary>Gets or sets the firmware version of the device, or <c>null</c> while it is not known.</summary>
    public Version? FirmwareVersion { get; set; }

    public ShellyAuthenticationPause HttpPause { get; }

    /// <summary>
    /// Gets the pause of the WebSocket. It is separate, because a WebSocket that cannot authenticate must not hold back
    /// polls and commands that can.
    /// </summary>
    public ShellyAuthenticationPause WebSocketPause { get; }

    public bool Matches(string? hostAddress, string? password) =>
        HostAddress == hostAddress && _password == password;

    /// <summary>
    /// Sends a GET request to an endpoint that needs no authentication. Without a password it uses the given client.
    /// </summary>
    public Task<HttpResponseMessage> SendOpenAsync(HttpClient openClient, string pathAndQuery, CancellationToken cancellationToken) =>
        SendOnceAsync(HasPassword ? Client : openClient, CreateUri(pathAndQuery), ShellyRequestKind.Poll, null, null, null, cancellationToken);

    /// <summary>
    /// Sends a GET request that only reads. Without a password it uses the given client.
    /// </summary>
    /// <exception cref="ShellyAuthenticationException">The device did not execute the request.</exception>
    public async Task<HttpResponseMessage> SendPollAsync(HttpClient openClient, string pathAndQuery, CancellationToken cancellationToken)
    {
        if (!HasPassword)
            return await SendAsync(openClient, pathAndQuery, ShellyRequestKind.Poll, null, null, cancellationToken);

        try
        {
            return await SendAsync(Client, pathAndQuery, ShellyRequestKind.Poll, null, null, cancellationToken);
        }
        catch (HttpRequestException exception) when (
            exception is { StatusCode: null, HttpRequestError: not HttpRequestError.ConnectionError } && HttpPause.Rejection is null)
        {
            // The connection closed without a response. Without a password, .NET sends such a poll again by itself. It
            // cannot do so here, where the count must be a new one.
            return await SendAsync(Client, pathAndQuery, ShellyRequestKind.Poll, null, null, cancellationToken);
        }
    }

    /// <summary>
    /// Sends a GET request that changes the device. It is sent a second time only when the device answers 401 and so did
    /// not execute it. It is never repeated when its outcome is unknown, such as after a timeout. With a password, it is
    /// not sent when it is superseded before its bytes are sent.
    /// </summary>
    /// <exception cref="ShellyAuthenticationException">The device did not execute the command.</exception>
    public Task<HttpResponseMessage> SendCommandAsync(
        string pathAndQuery, ShellyRequestKind kind, Func<bool>? isSuperseded, CancellationToken cancellationToken) =>
        SendAsync(Client, pathAndQuery, kind, isSuperseded, null, cancellationToken);

    /// <summary>
    /// Sends a JSON-RPC request with <c>POST /rpc</c>. Like a command, it is sent a second time only when the device answers
    /// 401 and so did not execute it, and it is never repeated when its outcome is unknown. A poll without a password uses
    /// the given client.
    /// </summary>
    /// <param name="openClient">The client for a poll without a password.</param>
    /// <param name="body">The UTF-8 JSON-RPC request, which must not change until the returned task completes.</param>
    /// <param name="kind">The kind of the RPC method: <see cref="ShellyRequestKind.Poll"/> when it only reads.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="ShellyAuthenticationException">The device did not execute the request.</exception>
    public Task<HttpResponseMessage> SendRpcAsync(
        HttpClient openClient, ReadOnlyMemory<byte> body, ShellyRequestKind kind, CancellationToken cancellationToken) =>
        SendAsync(HasPassword || kind != ShellyRequestKind.Poll ? Client : openClient, "/rpc", kind, null, body, cancellationToken);

    /// <summary>
    /// Creates the <c>auth</c> object that answers a WebSocket challenge.
    /// </summary>
    /// <exception cref="ShellyAuthenticationException">The password cannot be used at the moment.</exception>
    public JsonObject CreateWebSocketFrame(ShellyChallenge challenge)
    {
        ThrowIfFirmwareIsUnsupported();
        if (HttpPause.Rejection is { } rejection)
            throw rejection;

        return ShellyDigest.CreateFrame(_password!, challenge, RandomNumberGenerator.GetInt32(1, int.MaxValue));
    }

    // A body makes it a POST request, otherwise it is a GET request.
    private async Task<HttpResponseMessage> SendAsync(
        HttpClient client, string pathAndQuery, ShellyRequestKind kind, Func<bool>? isSuperseded, ReadOnlyMemory<byte>? body,
        CancellationToken cancellationToken)
    {
        var uri = CreateUri(pathAndQuery);
        if (!HasPassword)
        {
            var openResponse = await SendOnceAsync(client, uri, kind, null, null, body, cancellationToken);
            if (openResponse.StatusCode != HttpStatusCode.Unauthorized)
                return openResponse;

            openResponse.Dispose();
            throw new ShellyAuthenticationException(ShellyAuthenticationException.PasswordRequiredMessage);
        }

        if (HttpPause.TryEnter(kind, out var isProbe) is { } refusal)
            throw refusal;

        // A request has its nonce to itself while it runs. The device requires a higher count with every use of a nonce,
        // which concurrent requests on several connections could not guarantee, and waiting for each other would hold
        // back the stop of a cover. A nonce whose request failed is dropped, since that request can still arrive.
        // The probe asks for a new one, since it could fail twice otherwise: with an idle nonce and with the new one.
        var nonce = isProbe ? null : _nonces.Rent();
        var response = await SendOnceAsync(client, uri, kind, nonce, isSuperseded, body, cancellationToken);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            var challenge = ReadChallenge(response)
                ?? throw HttpPause.Start(ShellyAuthenticationException.UnsupportedChallengeMessage, isProbe);

            ThrowIfFirmwareIsUnsupported();
            nonce = _nonces.Create(challenge);
            response = await AnswerChallengeAsync(client, uri, kind, nonce, isProbe, isSuperseded, body, cancellationToken);
        }

        // Also after a 429, which is an answer.
        if (nonce is not null)
            _nonces.Return(nonce);

        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            response.Dispose();
            throw HttpPause.Start(ShellyAuthenticationException.ThrottledMessage, isProbe, HttpStatusCode.TooManyRequests);
        }

        // An error without authentication, such as 503, says nothing about the password.
        if (nonce is not null || response.IsSuccessStatusCode)
            HttpPause.ReportAccepted(isProbe);

        return response;
    }

    private async Task<HttpResponseMessage> AnswerChallengeAsync(
        HttpClient client, Uri uri, ShellyRequestKind kind, ShellyNonce nonce, bool isProbe, Func<bool>? isSuperseded,
        ReadOnlyMemory<byte>? body, CancellationToken cancellationToken)
    {
        var isStop = kind == ShellyRequestKind.Stop;
        var answers = isStop ? _stopChallengeAnswers : _challengeAnswers;
        var isEntered = await answers.WaitAsync(isStop ? MaximumStopDelay : Timeout.InfiniteTimeSpan, cancellationToken);
        try
        {
            // The password can have been rejected since the first request was sent. The nonce was not used, and returning
            // it keeps the device from holding it for an hour.
            if (!isProbe && HttpPause.Rejection is { } rejection)
            {
                _nonces.Return(nonce);
                throw rejection;
            }

            var response = await SendOnceAsync(client, uri, kind, nonce, isSuperseded, body, cancellationToken);
            if (response.StatusCode != HttpStatusCode.Unauthorized)
                return response;

            throw ReadChallenge(response) is { IsStale: true }
                ? new ShellyAuthenticationException(ShellyAuthenticationException.StaleMessage)
                : HttpPause.Start(ShellyAuthenticationException.PasswordRejectedMessage, isProbe);
        }
        finally
        {
            if (isEntered)
                answers.Release();
        }
    }

    private async Task<HttpResponseMessage> SendOnceAsync(
        HttpClient client, Uri uri, ShellyRequestKind kind, ShellyNonce? nonce, Func<bool>? isSuperseded,
        ReadOnlyMemory<byte>? body, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(body is null ? HttpMethod.Get : HttpMethod.Post, uri);
        if (body is not null || kind != ShellyRequestKind.Poll || nonce is not null)
            request.Content = new ShellyRequestContent(() => GetRefusal(kind, isSuperseded), body.GetValueOrDefault());

        if (nonce is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Digest", ShellyDigest.CreateHeaderParameter(
                _password!, nonce.Challenge.Realm, nonce.Challenge.Nonce, ++nonce.UseCount,
                RandomNumberGenerator.GetHexString(16, lowercase: true), request.Method.Method, uri.PathAndQuery));
        }

        HttpResponseMessage response;
        try
        {
            response = await client.SendAsync(request, cancellationToken);
        }
        catch (ShellyAuthenticationException) when (nonce is not null)
        {
            // Thrown by the content before anything was sent, so the nonce can be used again.
            _nonces.Return(nonce);
            throw;
        }

        if (HasPassword && (int)response.StatusCode is >= 300 and < 400)
        {
            response.Dispose();
            throw new ShellyAuthenticationException(ShellyAuthenticationException.RedirectedMessage, response.StatusCode);
        }

        return response;
    }

    // Checked when the connection is ready: a command must not try a rejected password or undo a newer command.
    private ShellyAuthenticationException? GetRefusal(ShellyRequestKind kind, Func<bool>? isSuperseded)
    {
        if (kind == ShellyRequestKind.Command && HttpPause.Rejection is { } rejection)
            return rejection;

        return isSuperseded?.Invoke() == true
            ? new ShellyAuthenticationException(ShellyAuthenticationException.SupersededMessage)
            : null;
    }

    /// <summary>
    /// Reads the challenge of a 401 response and disposes the response.
    /// </summary>
    /// <returns><c>null</c> when there is no supported challenge.</returns>
    private static ShellyChallenge? ReadChallenge(HttpResponseMessage response)
    {
        using (response)
        {
            return response.Headers.WwwAuthenticate
                .Select(header => ShellyChallenge.ParseHeader(header.Scheme, header.Parameter))
                .FirstOrDefault(challenge => challenge is not null);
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
