using System.Net;
using System.Net.WebSockets;
using System.Text;
using Namotion.Interceptor.Testing;
using Xunit;

namespace HomeBlaze.Cameras.Components.Tests.Streaming;

/// <summary>A browser that watches a <see cref="CameraStreamTestServer"/>. It only answers pings while it reads.</summary>
internal sealed class CameraStreamTestClient : IDisposable
{
    private readonly byte[] _buffer = new byte[64 * 1024];

    private readonly Uri _url;

    /// <param name="server">The server.</param>
    /// <param name="path">The path of the subject, with the query.</param>
    /// <param name="origin">The site of the page, null for a page of the server and empty for none.</param>
    /// <param name="host">The Host header, null for the address of the server.</param>
    /// <param name="version">The version of HTTP, null for 1.1.</param>
    public CameraStreamTestClient(CameraStreamTestServer server, string path = "Video", string? origin = null, string? host = null, Version? version = null)
    {
        _url = new Uri($"{server.Origin.Replace("http://", "ws://", StringComparison.Ordinal)}/camera-streams/{path}");
        Socket.Options.CollectHttpResponseDetails = true;
        Socket.Options.HttpVersion = version ?? HttpVersion.Version11;
        Socket.Options.HttpVersionPolicy = HttpVersionPolicy.RequestVersionExact;
        if (origin != string.Empty)
        {
            Socket.Options.SetRequestHeader("Origin", origin ?? server.Origin);
        }

        if (host is not null)
        {
            Socket.Options.SetRequestHeader("Host", host);
        }
    }

    public ClientWebSocket Socket { get; } = new();

    public static async Task<CameraStreamTestClient> ConnectAsync(CameraStreamTestServer server, string path = "Video", Version? version = null)
    {
        var client = new CameraStreamTestClient(server, path, version: version);
        await client.ConnectAsync();
        return client;
    }

    public async Task ConnectAsync()
    {
        using var invoker = new HttpMessageInvoker(new SocketsHttpHandler());
        using var timeout = new CancellationTokenSource(TestTimeouts.Default);
        await Socket.ConnectAsync(_url, invoker, timeout.Token);
    }

    /// <summary>Reads the two messages before the pictures.</summary>
    public async Task<(string ContentType, byte[] Header)> ReadStartAsync()
    {
        var (type, contentType) = await ReadAsync();
        Assert.Equal(WebSocketMessageType.Text, type);
        (type, var header) = await ReadAsync();
        Assert.Equal(WebSocketMessageType.Binary, type);
        return (Encoding.UTF8.GetString(contentType), header);
    }

    public async Task<VideoFragment> ReadFragmentAsync()
    {
        var (type, data) = await ReadAsync();
        Assert.Equal(WebSocketMessageType.Binary, type);
        return VideoFragment.Parse(data);
    }

    public async Task<(WebSocketMessageType Type, byte[] Data)> ReadAsync()
    {
        using var timeout = new CancellationTokenSource(TestTimeouts.Default);
        using var message = new MemoryStream();
        while (true)
        {
            var result = await Socket.ReceiveAsync(_buffer.AsMemory(), timeout.Token);
            await message.WriteAsync(_buffer.AsMemory(0, result.Count), timeout.Token);
            if (result.EndOfMessage)
            {
                return (result.MessageType, message.ToArray());
            }
        }
    }

    public async Task CloseAsync()
    {
        using var timeout = new CancellationTokenSource(TestTimeouts.Default);
        await Socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, timeout.Token);
    }

    public void Dispose() => Socket.Dispose();
}
