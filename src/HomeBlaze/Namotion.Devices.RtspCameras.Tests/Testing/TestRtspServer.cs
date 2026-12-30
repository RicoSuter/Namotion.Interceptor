using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Namotion.Devices.RtspCameras.Tests.Testing;

/// <summary>
/// A camera on the loopback interface that plays a fixture in a loop in real time: the one with High profile at
/// <see cref="Url"/>, the one with Baseline profile at <see cref="LowResolutionUrl"/>.
/// </summary>
public sealed partial class TestRtspServer : IAsyncDisposable
{
    public const string BasicChallenge = "Basic realm=\"Camera\"";
    public const string DigestChallenge = "Digest realm=\"Camera\", nonce=\"6fdf3a91\"";

    private const byte PayloadType = 96;
    private const int FirstSequenceNumber = ushort.MaxValue - 5; // So that the numbers soon start over
    private const string Session = "12345678";

    private static readonly TimeSpan PictureInterval = TimeSpan.FromSeconds(1) / 15;

    private readonly TcpListener _listener;
    private static ReadOnlySpan<byte> Source => [0, 0, 0, 1];

    private readonly CancellationTokenSource _stopping = new();
    private readonly Lock _lock = new();
    private readonly List<TcpClient> _clients = [];
    private readonly List<Task> _connections = [];
    private readonly List<string> _receivedRequests = [];
    private readonly List<string> _receivedAuthorizations = [];
    private readonly TaskCompletionSource _discarding = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Task _accepting;

    private uint _nonceCount;
    private int _connectionCount;
    private int _sessionCount;

    /// <param name="address">Another loopback address than that of IPv4.</param>
    public TestRtspServer(IPAddress? address = null)
    {
        _listener = new TcpListener(address ?? IPAddress.Loopback, 0);
        _listener.Start();
        _accepting = AcceptAsync();
    }

    /// <summary>The path and query of <see cref="Url"/>, with escaped characters.</summary>
    public string Path { get; init; } = "/stream1";

    /// <summary>Without a username, no login is needed.</summary>
    public string? Username { get; init; }

    public string? Password { get; init; }

    /// <summary>The offered logins, each in its own header.</summary>
    public IReadOnlyList<string> Challenges { get; set; } = [DigestChallenge];

    public bool HasParameterSetsInDescription { get; init; } = true;

    public bool HasParameterSetsInVideo { get; init; } = true;

    /// <summary>The channel that the camera chooses for the video, whatever the client asked for.</summary>
    public int VideoChannel { get; init; }

    /// <summary>What the camera answers about the transport, null for video on <see cref="VideoChannel"/>.</summary>
    public string? Transport { get; init; }

    public int SessionTimeoutSeconds { get; init; } = 60;

    /// <summary>The method after whose answer the camera reads nothing more.</summary>
    public string? StopsReadingAfter { get; init; }

    /// <summary>Changes the description before it is sent.</summary>
    public Func<string, string>? EditDescription { get; init; }

    /// <summary>The data to send in place of the answer to a method, or null for the usual answer.</summary>
    public Func<string, IEnumerable<byte[]>?>? AnswerInstead { get; init; }

    /// <summary>Whether the video packet with this index is numbered but not sent, as when the buffer of a camera is full.</summary>
    public Func<int, bool>? IsLost { get; init; }

    /// <summary>The data to send once in place of the video, followed by silence.</summary>
    public IEnumerable<byte[]>? PlayInstead { get; init; }

    public Uri Url => new(HostUrl + Path);

    public Uri LowResolutionUrl => new(HostUrl + "/stream2");

    /// <summary>How many connections were opened so far.</summary>
    public int ConnectionCount => Volatile.Read(ref _connectionCount);

    public int OpenConnectionCount
    {
        get
        {
            lock (_lock)
            {
                return _clients.Count;
            }
        }
    }

    /// <summary>The sessions that were set up and not ended by a request. Closing the connection does not end them.</summary>
    public int SessionCount => Volatile.Read(ref _sessionCount);

    /// <summary>The method and URL of each request.</summary>
    public IReadOnlyList<string> ReceivedRequests => Copy(_receivedRequests);

    /// <summary>The value of each authorization header.</summary>
    public IReadOnlyList<string> ReceivedAuthorizations => Copy(_receivedAuthorizations);

    private string HostUrl => $"rtsp://{_listener.LocalEndpoint}";

    /// <summary>An RTP packet with video, for <see cref="PlayInstead"/>. It is numbered when it is sent.</summary>
    public static byte[] CreatePacket(ReadOnlySpan<byte> payload, uint timestamp, bool isMarked = false, int channel = 0, byte type = PayloadType) =>
        CreateInterleaved(
            [
                0x80, (byte)(isMarked ? type | 0x80 : type), 0, 0,
                (byte)(timestamp >> 24), (byte)(timestamp >> 16), (byte)(timestamp >> 8), (byte)timestamp,
                .. Source,
                .. payload
            ], channel);

    /// <summary>Data that is sent between the messages of RTSP.</summary>
    public static byte[] CreateInterleaved(ReadOnlySpan<byte> data, int channel = 0) =>
        [(byte)'$', (byte)channel, (byte)(data.Length >> 8), (byte)data.Length, .. data];

    /// <summary>Reads what came after <see cref="StopsReadingAfter"/>, because the end of the connection comes only after it.</summary>
    public void DiscardUnread() => _discarding.TrySetResult();

    /// <summary>Closes all open connections, optionally with a reset. New ones are accepted.</summary>
    public void DropConnections(bool isReset = false)
    {
        lock (_lock)
        {
            _clients.ForEach(client =>
            {
                if (isReset)
                {
                    client.Client.Close(0);
                }

                client.Close();
            });
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stopping.CancelAsync();
        await _accepting;
        _listener.Dispose();
        DropConnections();
        await Task.WhenAll(_connections);
        _stopping.Dispose();
    }

    private string[] Copy(List<string> items)
    {
        lock (_lock)
        {
            return [.. items];
        }
    }

    private async Task AcceptAsync()
    {
        try
        {
            while (true)
            {
                var client = await _listener.AcceptTcpClientAsync(_stopping.Token);
                client.ReceiveBufferSize = 64 * 1024; // So that StopsReadingAfter blocks the client soon
                lock (_lock)
                {
                    _clients.Add(client);
                }

                Interlocked.Increment(ref _connectionCount);
                _connections.Add(Task.Run(() => ServeAsync(client), CancellationToken.None));
            }
        }
        catch (OperationCanceledException)
        {
            // The server is disposed.
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using var closing = CancellationTokenSource.CreateLinkedTokenSource(_stopping.Token);
        var playing = Task.CompletedTask;
        try
        {
            using var reader = new StreamReader(client.GetStream(), Encoding.UTF8, leaveOpen: true);
            var streamUrl = HostUrl + Path;
            while (await ReadRequestAsync(reader, closing.Token) is { } request)
            {
                if (request.Url == LowResolutionUrl.AbsoluteUri)
                {
                    streamUrl = request.Url;
                }

                if (AnswerInstead?.Invoke(request.Method) is { } instead)
                {
                    Send(client, instead);
                    continue;
                }

                var answer = Answer(request, streamUrl);
                Send(client, [answer]);
                if (request.Method == "PLAY" && answer.AsSpan().StartsWith("RTSP/1.0 200"u8))
                {
                    playing = PlayAsync(client, GetFixture(streamUrl), closing.Token);
                }

                if (request.Method == StopsReadingAfter)
                {
                    await _discarding.Task.WaitAsync(closing.Token);
                    await client.GetStream().CopyToAsync(Stream.Null, closing.Token);
                    return;
                }
            }
        }
        catch (Exception exception) when (IsClosed(exception))
        {
            // The client, DropConnections or the disposal closed the connection.
        }
        finally
        {
            await closing.CancelAsync();
            client.Dispose();
            await playing;
            lock (_lock)
            {
                _clients.Remove(client);
            }
        }
    }

    private string GetFixture(string streamUrl) =>
        streamUrl == LowResolutionUrl.AbsoluteUri ? "ball-baseline.h264" : "ball-high.h264";

    private async Task PlayAsync(TcpClient client, string fixture, CancellationToken cancellationToken)
    {
        var packetCount = 0;
        try
        {
            if (PlayInstead is not null)
            {
                Send(client, NumberPackets(PlayInstead));
                return;
            }

            var pictures = H264Fixture.LoadPictures(fixture);
            var timestamp = 0u;
            using var timer = new PeriodicTimer(PictureInterval);
            while (true)
            {
                foreach (var picture in pictures)
                {
                    Send(client, NumberPackets(PackPicture(picture, timestamp)));
                    timestamp += H264Fixture.TimestampStep;
                    await timer.WaitForNextTickAsync(cancellationToken);
                }
            }
        }
        catch (Exception exception) when (IsClosed(exception))
        {
            // The connection is closed.
        }

        IEnumerable<byte[]> NumberPackets(IEnumerable<byte[]> messages)
        {
            foreach (var message in messages)
            {
                var isLost = false;
                if (message.Length > 16 && message[0] == '$' && message.AsSpan(12, 4).SequenceEqual(Source))
                {
                    BinaryPrimitives.WriteUInt16BigEndian(message.AsSpan(6), (ushort)(FirstSequenceNumber + packetCount));
                    isLost = IsLost?.Invoke(packetCount) == true;
                    packetCount++;
                }

                if (!isLost)
                {
                    yield return message;
                }
            }
        }
    }

    private static void Send(TcpClient client, IEnumerable<byte[]> messages)
    {
        foreach (var message in messages)
        {
            // Answers are sent while the video plays.
            lock (client)
            {
                client.GetStream().Write(message);
            }
        }
    }

    private static bool IsClosed(Exception exception) =>
        exception is IOException or ObjectDisposedException or OperationCanceledException or InvalidOperationException;

    private IEnumerable<byte[]> PackPicture(byte[][] units, uint timestamp)
    {
        var payloads = H264Fixture.PackFragmented(units.Where(unit => HasParameterSetsInVideo || (unit[0] & 0x1F) is not (7 or 8))).ToList();
        for (var index = 0; index < payloads.Count; index++)
        {
            yield return CreatePacket(payloads[index], timestamp, index == payloads.Count - 1, VideoChannel);
        }
    }

    private async Task<Request?> ReadRequestAsync(StreamReader reader, CancellationToken cancellationToken)
    {
        if (await reader.ReadLineAsync(cancellationToken) is not { } requestLine)
        {
            return null;
        }

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        while (await reader.ReadLineAsync(cancellationToken) is { Length: > 0 } line)
        {
            var colon = line.IndexOf(':');
            headers[line[..colon]] = line[(colon + 1)..].Trim();
        }

        var parts = requestLine.Split(' ');
        var request = parts.Length == 3 ? new Request(parts[0], parts[1], headers) : new Request("", requestLine, headers);
        lock (_lock)
        {
            _receivedRequests.Add($"{request.Method} {request.Url}");
            if (request.Authorization is { } authorization)
            {
                _receivedAuthorizations.Add(authorization);
            }
        }

        return request;
    }

    private byte[] Answer(Request request, string streamUrl)
    {
        if (Username is not null && !IsAuthorized(request))
        {
            return CreateAnswer(request, "401 Unauthorized", [.. Challenges.Select(challenge => $"WWW-Authenticate: {challenge}")]);
        }

        var baseUrl = streamUrl + "/live/";
        var hasSession = request.Headers.GetValueOrDefault("Session") == Session;
        return request.Method switch
        {
            "OPTIONS" when hasSession => CreateAnswer(request, "200 OK", [$"Session: {Session}"]),
            "DESCRIBE" when request.Url == streamUrl =>
                CreateAnswer(request, "200 OK", [$"Content-Base: {baseUrl}"], CreateDescription(streamUrl)),
            "SETUP" when request.Url == baseUrl + "track1" && Interlocked.Increment(ref _sessionCount) > 0 =>
                CreateAnswer(request, "200 OK", [
                    $"Transport: {Transport ?? $"RTP/AVP/TCP;unicast;interleaved={VideoChannel}-{VideoChannel + 1}"}",
                    $"Session: {Session};timeout={SessionTimeoutSeconds}"]),
            "TEARDOWN" when request.Url == baseUrl && hasSession && Interlocked.Decrement(ref _sessionCount) >= 0 =>
                CreateAnswer(request, "200 OK", []),
            "PLAY" when request.Url == baseUrl && hasSession => CreateAnswer(request, "200 OK", [$"Session: {Session}"]),
            "" => CreateAnswer(request, "400 Bad Request", []),
            _ => CreateAnswer(request, "404 Not Found", [])
        };
    }

    private static byte[] CreateAnswer(Request request, string status, IEnumerable<string> headers, string body = "") =>
        Encoding.UTF8.GetBytes(string.Join("\r\n", [
            $"RTSP/1.0 {status}",
            $"CSeq: {request.Headers.GetValueOrDefault("CSeq")}",
            .. headers,
            .. body.Length > 0 ? ["Content-Type: application/sdp", $"Content-Length: {body.Length}"] : Array.Empty<string>(),
            "",
            body]));

    private string CreateDescription(string streamUrl)
    {
        var units = H264Fixture.LoadPictures(GetFixture(streamUrl))[0];
        var parameterSets = string.Join(',', units.Where(unit => (unit[0] & 0x1F) is 7 or 8).Select(Convert.ToBase64String));
        var format = HasParameterSetsInDescription ? $"packetization-mode=1; sprop-parameter-sets={parameterSets}" : "packetization-mode=1";
        var description =
            $"""
            v=0
            o=- 1 1 IN IP4 127.0.0.1
            s=Test
            t=0 0
            a=control:*
            m=audio 0 RTP/AVP 8
            a=rtpmap:8 PCMA/8000
            a=control:track2
            m=video 0 RTP/AVP {PayloadType}
            c=IN IP4 0.0.0.0
            b=AS:4096
            a=control:track1
            a=rtpmap:{PayloadType} H264/90000
            a=fmtp:{PayloadType} {format}

            """.ReplaceLineEndings("\r\n");
        return EditDescription?.Invoke(description) ?? description;
    }

    private bool IsAuthorized(Request request)
    {
        if (request.Authorization is not { } authorization)
        {
            return false;
        }

        if (authorization.StartsWith("Basic ", StringComparison.Ordinal))
        {
            return Challenges.Any(challenge => challenge.StartsWith("Basic", StringComparison.Ordinal)) &&
                authorization["Basic ".Length..] == Convert.ToBase64String(Encoding.UTF8.GetBytes($"{Username}:{Password}"));
        }

        // The rules of a digest, RFC 7616. With a quality of protection, each request needs a higher count.
        var values = ReadHeaderValues(authorization);
        var offer = Challenges.Select(ReadHeaderValues).FirstOrDefault(offer => offer.GetValueOrDefault("nonce") == values["nonce"]);
        if (offer is null || !new[] { "realm", "algorithm", "opaque" }.All(name => values.GetValueOrDefault(name) == offer.GetValueOrDefault(name)))
        {
            return false;
        }

        var isSha256 = offer.GetValueOrDefault("algorithm") == "SHA-256";
        var secret = Hash($"{Username}:{values["realm"]}:{Password}", isSha256);
        var target = Hash($"{request.Method}:{request.Url}", isSha256);
        var nonce = values["nonce"];
        if (offer.GetValueOrDefault("qop") is { } quality)
        {
            var count = Convert.ToUInt32(values["nc"], 16);
            if (count <= _nonceCount)
            {
                return false;
            }

            _nonceCount = count;
            nonce += $":{values["nc"]}:{values["cnonce"]}:{quality}";
        }

        return values["uri"] == request.Url && values["response"] == Hash($"{secret}:{nonce}:{target}", isSha256);
    }

    private static Dictionary<string, string> ReadHeaderValues(string text) =>
        HeaderValueRegex().Matches(text).ToDictionary(match => match.Groups[1].Value, match => match.Groups[2].Value);

    private static string Hash(string text, bool isSha256)
    {
        var data = Encoding.UTF8.GetBytes(text);
        return Convert.ToHexStringLower(isSha256 ? SHA256.HashData(data) : MD5.HashData(data));
    }

    [GeneratedRegex("(\\w+)=\"?([^\",]*)\"?")]
    private static partial Regex HeaderValueRegex();

    private sealed record Request(string Method, string Url, IReadOnlyDictionary<string, string> Headers)
    {
        public string? Authorization => Headers.GetValueOrDefault("Authorization");
    }
}
