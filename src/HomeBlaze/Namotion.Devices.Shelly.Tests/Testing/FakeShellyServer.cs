using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Namotion.Devices.Shelly.Tests.Testing;

/// <summary>
/// A Shelly device on a loopback socket. It checks digests with its own implementation, written from the Shelly
/// documentation, so that an error in the client calculation is not repeated here.
/// </summary>
internal sealed class FakeShellyServer : IAsyncDisposable
{
    public const string Realm = "shellytest-001122334455";

    // Encodes as "+/+/".
    private static readonly byte[] Base64SymbolBytes = [0xFB, 0xFF, 0xBF];

    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _cancellation = new();
    private readonly ConcurrentQueue<FakeShellyRequest> _requests = new();
    private readonly ConcurrentQueue<JsonElement> _webSocketFrames = new();
    private readonly ConcurrentQueue<string> _executed = new();

    // The value is the client name of the connection once it has sent an authorized request.
    private readonly ConcurrentDictionary<WebSocket, string?> _webSockets = new();

    // As the firmware does: notifications go to the latest connection of each client name, and only once that name has
    // sent an authorized request.
    private readonly ConcurrentDictionary<string, WebSocket> _webSocketsBySource = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _lastCounts = new();
    private readonly HashSet<string> _issuedNonces = [];
    private readonly Lock _lock = new();
    private readonly Task _acceptTask;
    private int _failedAuthentications;
    private int _nonceNumber;
    private int _throttledRequests;
    private int _droppedPolls;

    public FakeShellyServer()
    {
        _listener.Start();
        _acceptTask = AcceptAsync();
    }

    public string HostAddress => "127.0.0.1:" + ((IPEndPoint)_listener.LocalEndpoint).Port;

    /// <summary>Gets or sets the password, or <c>null</c> when authentication is disabled on the device.</summary>
    public string? Password { get; set; }

    /// <summary>Gets or sets the password of the WebSocket when it differs from the one of HTTP.</summary>
    public string? WebSocketPassword { get; set; }

    /// <summary>Gets or sets the firmware version, which selects the authentication of 2.x or the one before it.</summary>
    public string Version { get; set; } = "2.0.1";

    public string? ChallengeHeader { get; set; }

    /// <summary>Gets or sets where everything except /shelly is redirected, also the WebSocket.</summary>
    public string? RedirectLocation { get; set; }

    public bool IsDeviceInfoRedirected { get; set; }

    public bool IsUnavailable { get; set; }

    /// <summary>Gets or sets a value indicating whether a new WebSocket is refused with 503.</summary>
    public bool IsWebSocketRefused { get; set; }

    public string CoverState { get; set; } = "stopped";

    /// <summary>Gets or sets a value indicating whether /shelly reports that the device requires a password.</summary>
    public bool IsAuthenticationReported { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether /shelly leaves out auth_en, as firmware that does not report it.</summary>
    public bool IsAuthenticationFieldOmitted { get; set; }

    /// <summary>Gets or sets the challenge of a request whose authentication failed.</summary>
    public string? ChallengeHeaderAfterFailure { get; set; }

    /// <summary>Gets or sets a delay of the 401 response to a request.</summary>
    public Func<FakeShellyRequest, Task>? ChallengeDelay { get; set; }

    /// <summary>Gets or sets a value indicating whether a connection closes when a second request arrives on it, as when it was idle for too long.</summary>
    public bool IsReusedConnectionClosed { get; set; }

    /// <summary>Gets or sets a value indicating whether every WebSocket frame gets a new challenge for the first request.</summary>
    public bool IsWebSocketAlwaysChallenging { get; set; }

    /// <summary>Gets or sets a value indicating whether nonces of 2.x contain '+' and '/', as many base64 nonces of real firmware do.</summary>
    public bool IsNonceWithBase64Symbols { get; set; }

    public bool IsCommandDroppedAfterExecution { get; set; }

    public TaskCompletionSource? CommandGate { get; set; }

    /// <summary>Gets or sets the handler that answers an authorized <c>POST /rpc</c> with the body of its response.</summary>
    public Func<string, byte[]>? RpcHandler { get; set; }

    // Firmware before 1.0.2 leaves the query out of its digest.
    private bool IsQueryHashed => !Version.StartsWith('0') && Version is not ("1.0.0" or "1.0.1");

    private bool IsLegacy => Version.StartsWith('0') || Version.StartsWith('1');

    public IReadOnlyList<FakeShellyRequest> Requests => [.. _requests];

    public int ProtectedRequestCount => _requests.Count(request => request.Target != "/shelly" && !request.IsWebSocketUpgrade);

    public IReadOnlyList<FakeShellyRequest> CommandRequests => [.. _requests.Where(request => request.IsCommand)];

    public IReadOnlyList<JsonElement> WebSocketFrames => [.. _webSocketFrames];

    /// <summary>Gets the targets and WebSocket methods that were authorized, in order.</summary>
    public IReadOnlyList<string> Executed => [.. _executed];

    public int FailedAuthentications => Volatile.Read(ref _failedAuthentications);

    public int IssuedNonceCount => Volatile.Read(ref _nonceNumber);

    public int WebSocketCount => _webSockets.Count;

    /// <summary>Forgets every nonce, as after its lifetime or a restart of the device.</summary>
    public void ExpireNonces()
    {
        lock (_lock)
        {
            _issuedNonces.Clear();
        }
    }

    /// <summary>Answers the next protected requests with 429.</summary>
    public void ThrottleNextRequests(int count) => Volatile.Write(ref _throttledRequests, count);

    /// <summary>Accepts the next authenticated polls, which uses up their count, but closes the connection without a response.</summary>
    public void DropNextAuthenticatedPolls(int count) => Volatile.Write(ref _droppedPolls, count);

    public void AbortWebSockets()
    {
        foreach (var webSocket in _webSockets.Keys)
        {
            webSocket.Abort();
        }
    }

    /// <summary>Sends a notification, routed as described on <see cref="_webSocketsBySource"/>.</summary>
    public async Task PushAsync(string json)
    {
        foreach (var webSocket in _webSocketsBySource.Values)
        {
            await webSocket.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, true, _cancellation.Token);
        }
    }

    public static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    private async Task AcceptAsync()
    {
        while (!_cancellation.IsCancellationRequested)
        {
            try
            {
                _ = ServeAsync(await _listener.AcceptTcpClientAsync(_cancellation.Token));
            }
            catch (Exception exception) when (exception is OperationCanceledException or SocketException or InvalidOperationException)
            {
                return;
            }
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using var _ = client;
        try
        {
            var stream = client.GetStream();
            for (var isReused = false; await ReadRequestAsync(stream) is { } request; isReused = true)
            {
                if (isReused && IsReusedConnectionClosed)
                {
                    return;
                }

                _requests.Enqueue(request);
                if (request.IsWebSocketUpgrade && IsWebSocketRefused)
                {
                    await stream.WriteAsync(Response("503 Service Unavailable", ""), _cancellation.Token);
                    return;
                }

                if (request.IsWebSocketUpgrade && RedirectLocation is null)
                {
                    await ServeWebSocketAsync(stream, request);
                    return;
                }

                if (await CreateResponseAsync(request) is not { } response)
                {
                    return;
                }

                await stream.WriteAsync(response, _cancellation.Token);
            }
        }
        catch (Exception exception) when (exception is IOException or OperationCanceledException or WebSocketException or ObjectDisposedException)
        {
            // The client or the test closed the connection.
        }
    }

    private async Task<FakeShellyRequest?> ReadRequestAsync(NetworkStream stream)
    {
        var text = new StringBuilder();
        var buffer = new byte[1];
        while (!text.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
        {
            if (await stream.ReadAsync(buffer, _cancellation.Token) == 0)
            {
                return null;
            }

            text.Append((char)buffer[0]);
        }

        var lines = text.ToString().Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        var requestLine = lines[0].Split(' ');
        var headers = lines.Skip(1)
            .Select(line => line.Split(':', 2))
            .ToDictionary(parts => parts[0], parts => parts[1].Trim(), StringComparer.OrdinalIgnoreCase);

        var body = new byte[headers.TryGetValue("Content-Length", out var length) ? int.Parse(length, CultureInfo.InvariantCulture) : 0];
        await stream.ReadExactlyAsync(body, _cancellation.Token);
        return new FakeShellyRequest(requestLine[0], requestLine[1], headers, Encoding.UTF8.GetString(body));
    }

    /// <returns>The response, or <c>null</c> to close the connection without one.</returns>
    private async Task<byte[]?> CreateResponseAsync(FakeShellyRequest request)
    {
        if (request.Target == "/shelly" && !IsDeviceInfoRedirected)
        {
            return Response("200 OK", $$"""
                { "id": "{{Realm}}", "mac": "001122334455", "gen": 2, "ver": "{{Version}}", {{(IsAuthenticationFieldOmitted ? "\"ok\": true" : "\"auth_en\": " + (Password is null || !IsAuthenticationReported ? "false" : "true"))}} }
                """);
        }

        if (RedirectLocation is not null)
        {
            return Response("307 Temporary Redirect", "", $"Location: {RedirectLocation}{request.Target}\r\n");
        }

        if (IsUnavailable)
        {
            return Response("503 Service Unavailable", "");
        }

        if (TryThrottle())
        {
            return Response("429 Too Many Requests", "");
        }

        if (Password is { } password && Authorize(request, password) is { } challenge)
        {
            if (ChallengeDelay is { } delay)
            {
                await delay(request).WaitAsync(_cancellation.Token);
            }

            return Response("401 Unauthorized", "", $"WWW-Authenticate: {(request.Authorization is null ? ChallengeHeader : ChallengeHeaderAfterFailure ?? ChallengeHeader) ?? challenge}\r\n");
        }

        _executed.Enqueue(request.Target);

        if (request.IsRpc)
        {
            return Response("200 OK", RpcHandler?.Invoke(request.Body) ?? Encoding.UTF8.GetBytes("""{ "id": 1, "result": {} }"""));
        }

        if (!request.IsCommand && request.Authorization is not null && Interlocked.Decrement(ref _droppedPolls) >= 0)
        {
            return null;
        }

        if (request.IsCommand)
        {
            if (CommandGate is { } gate)
            {
                await gate.Task.WaitAsync(_cancellation.Token);
            }

            return IsCommandDroppedAfterExecution ? null : Response("200 OK", """{ "was_on": false }""");
        }

        return Response("200 OK", request.Target.StartsWith("/rpc/Shelly.GetComponents", StringComparison.Ordinal)
            ? """{ "components": [], "cfg_rev": 7, "offset": 0, "total": 0 }"""
            : StatusJson);
    }

    private string StatusJson => $$"""
        { "switch:0": { "id": 0, "output": false }, "cover:0": { "id": 0, "state": "{{CoverState}}", "current_pos": 50 }, "em:0": { "id": 0, "total_act_power": 250.0 }, "sys": { "cfg_rev": 7 } }
        """;

    private static byte[] Response(string status, string body, string headers = "") =>
        Response(status, Encoding.UTF8.GetBytes(body), headers);

    private static byte[] Response(string status, byte[] body, string headers = "") =>
        [.. Encoding.UTF8.GetBytes($"HTTP/1.1 {status}\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\n{headers}\r\n"), .. body];

    private bool TryThrottle()
    {
        lock (_lock)
        {
            if (_throttledRequests == 0)
            {
                return false;
            }

            _throttledRequests--;
            return true;
        }
    }

    /// <returns>The challenge, or <c>null</c> when the request is authorized.</returns>
    private string? Authorize(FakeShellyRequest request, string password)
    {
        var isStale = false;
        if (request.Authorization is { } authorization)
        {
            // Firmware before 2.0.1 splits the parameters at every comma, also inside quotes.
            var parameters = authorization["Digest ".Length..].Split(',')
                .Select(part => Regex.Match(part.Trim(), "^(\\w+)=\"?(.*?)\"?$"))
                .Where(match => match.Success)
                .ToDictionary(match => match.Groups[1].Value, match => match.Groups[2].Value);

            var expected = Hash(
                Hash($"admin:{Realm}:{password}") + $":{parameters["nonce"]}:{parameters["nc"]}:{parameters["cnonce"]}:auth:" +
                Hash($"{request.Method}:{(IsQueryHashed ? request.Target : request.Target.Split('?')[0])}"));
            if (parameters["response"] == expected && parameters["uri"] == request.Target &&
                parameters["username"] == "admin" && parameters["realm"] == Realm && parameters["algorithm"] == "SHA-256")
            {
                if (TryUseNonce(parameters["nonce"], parameters["nc"], out isStale))
                {
                    return null;
                }
            }

            if (!isStale)
            {
                Interlocked.Increment(ref _failedAuthentications);
            }
        }

        // Firmware before 2.0.0 knows no stale parameter.
        return $"Digest qop=\"auth\", realm=\"{Realm}\", nonce=\"{IssueNonce(isHexadecimal: true)}\", algorithm=SHA-256" +
            (isStale && !IsLegacy ? ", stale=true" : "");
    }

    private string IssueNonce(bool isHexadecimal)
    {
        var number = Interlocked.Increment(ref _nonceNumber);
        var nonce = !IsLegacy
            ? Convert.ToBase64String([.. (IsNonceWithBase64Symbols ? Base64SymbolBytes : []), .. Encoding.ASCII.GetBytes($"nonce-{number:D4}")])
            : (1_625_053_638 + number).ToString(isHexadecimal ? "x" : "d", CultureInfo.InvariantCulture);
        lock (_lock)
        {
            _issuedNonces.Add(nonce);
        }

        return nonce;
    }

    private bool TryUseNonce(string nonce, string count, out bool isStale)
    {
        lock (_lock)
        {
            isStale = !_issuedNonces.Contains(nonce);
            if (isStale || IsLegacy)
            {
                return !isStale;
            }

            var number = count.Length == 8 ? int.Parse(count, NumberStyles.HexNumber, CultureInfo.InvariantCulture) : -1;
            if (number <= _lastCounts.GetValueOrDefault(nonce))
            {
                return false;
            }

            _lastCounts[nonce] = number;
            return true;
        }
    }

    private async Task ServeWebSocketAsync(NetworkStream stream, FakeShellyRequest request)
    {
#pragma warning disable CA5350 // The WebSocket handshake requires SHA-1.
        var accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(
            request.Headers["Sec-WebSocket-Key"] + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
#pragma warning restore CA5350
        await stream.WriteAsync(Encoding.ASCII.GetBytes(
            $"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: {accept}\r\n\r\n"), _cancellation.Token);

        using var webSocket = WebSocket.CreateFromStream(stream, new WebSocketCreationOptions { IsServer = true });
        _webSockets[webSocket] = null;
        try
        {
            var buffer = new byte[16 * 1024];
            while (true)
            {
                var result = await webSocket.ReceiveAsync(buffer, _cancellation.Token);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    return;
                }

                var frame = JsonSerializer.Deserialize<JsonElement>(buffer.AsSpan(0, result.Count));
                _webSocketFrames.Enqueue(frame);
                var frameText = Encoding.UTF8.GetString(buffer, 0, result.Count);
                await webSocket.SendAsync(
                    Encoding.UTF8.GetBytes(CreateWebSocketResponse(webSocket, frame, frameText)), WebSocketMessageType.Text, true, _cancellation.Token);
            }
        }
        finally
        {
            if (_webSockets.TryRemove(webSocket, out var source) && source is not null)
            {
                _webSocketsBySource.TryRemove(KeyValuePair.Create(source, webSocket));
            }
        }
    }

    private string CreateWebSocketResponse(WebSocket webSocket, JsonElement frame, string frameText)
    {
        var id = frame.GetProperty("id").GetInt32();
        if (TryThrottle())
        {
            return $$"""{ "id": {{id}}, "src": "{{Realm}}", "error": { "code": 429, "message": "Too Many Requests" } }""";
        }

        if (IsWebSocketAlwaysChallenging)
        {
            id = 1;
        }

        var isStale = false;
        if ((WebSocketPassword ?? Password) is { } password && (!AuthorizeFrame(frame, frameText, password, out isStale) || IsWebSocketAlwaysChallenging))
        {
            var nonce = IssueNonce(isHexadecimal: false);
            var message = IsLegacy
                ? $$"""{"auth_type": "digest", "nonce": {{nonce}}, "nc": 1, "realm": "{{Realm}}", "algorithm": "SHA-256"}"""
                : $$"""{"auth_type": "digest", "nonce": "{{nonce}}", "realm": "{{Realm}}", "algorithm": "SHA-256"}""";
            return $$"""{ "id": {{id}}, "src": "{{Realm}}", "error": { "code": 401, "message": {{JsonSerializer.Serialize(message)}} } }""";
        }

        _executed.Enqueue(frame.GetProperty("method").GetString()!);
        var source = frame.GetProperty("src").GetString()!;
        _webSockets[webSocket] = source;
        _webSocketsBySource[source] = webSocket;

        return $$"""{ "id": {{id}}, "src": "{{Realm}}", "result": {{StatusJson}} }""";
    }

    private bool AuthorizeFrame(JsonElement frame, string frameText, string password, out bool isStale)
    {
        isStale = false;
        if (!frame.TryGetProperty("auth", out var auth))
        {
            return false;
        }

        // Firmware before 2.0.0 ignores the count of the frame and always hashes 1. It also expects a numeric nonce.
        var nonce = IsLegacy ? auth.GetProperty("nonce").GetInt64().ToString(CultureInfo.InvariantCulture) : auth.GetProperty("nonce").GetString()!;
        var count = IsLegacy ? "1" : auth.GetProperty("nc").GetString()!;
        var expected = Hash(
            Hash($"admin:{Realm}:{password}") + $":{nonce}:{count}:{auth.GetProperty("cnonce").GetInt64()}:auth:" +
            Hash("dummy_method:dummy_uri"));

        // Firmware 2.x takes the nonce from the frame as written: an escape such as \u002B does not match its nonce.
        if (auth.GetProperty("response").GetString() == expected &&
            (IsLegacy || frameText.Contains($"\"{nonce}\"", StringComparison.Ordinal)) &&
            auth.GetProperty("username").GetString() == "admin" &&
            auth.GetProperty("realm").GetString() == Realm &&
            auth.GetProperty("algorithm").GetString() == "SHA-256" &&
            TryUseNonce(nonce, count, out isStale))
        {
            return true;
        }

        if (!isStale)
        {
            Interlocked.Increment(ref _failedAuthentications);
        }

        return false;
    }

    public async ValueTask DisposeAsync()
    {
        await _cancellation.CancelAsync();
        _listener.Stop();
        await _acceptTask;
    }
}
