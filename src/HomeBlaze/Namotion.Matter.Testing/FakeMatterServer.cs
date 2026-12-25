using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Testing;
using Namotion.Matter.Server;

namespace Namotion.Matter.Testing;

/// <summary>
/// A fake matterjs-server on a loopback port or a Unix socket, which sends the server information, records requests
/// and answers them through <see cref="Handler"/>, for tests that drive the real WebSocket client.
/// </summary>
public sealed class FakeMatterServer : IAsyncDisposable
{
    private readonly TaskCompletionSource<WebSocket> _client = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _closeClient = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // Not disposed: a connection handler can still send while the server stops.
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private WebApplication _application = null!;
    private string? _unixSocketPath;

    // Set by a test while connection handlers read them on other threads.
    private volatile Func<JsonObject, JsonNode?>? _handler = _ => null;
    private volatile bool _leaveUnansweredRequestsOpen;
    private volatile bool _pauseReceiving;

    private FakeMatterServer()
    {
    }

    public Uri Url { get; private set; } = null!;

    /// <summary>The first message sent to a connecting client, or null to send none.</summary>
    public JsonObject? ServerInfo { get; set; } = CreateServerInfo(schemaVersion: 15, minSupportedSchemaVersion: 11);

    /// <summary>The frame type of <see cref="ServerInfo"/>, which the real server always sends as text.</summary>
    public WebSocketMessageType ServerInfoMessageType { get; set; } = WebSocketMessageType.Text;

    /// <summary>Answers a request with its <c>result</c>, or throws <see cref="FakeMatterServerErrorException"/>; null sends no answer.</summary>
    public Func<JsonObject, JsonNode?>? Handler
    {
        get => _handler;
        set => _handler = value;
    }

    /// <summary>Whether a request without a handler result is left unanswered rather than answered with a null result.</summary>
    public bool LeaveUnansweredRequestsOpen
    {
        get => _leaveUnansweredRequestsOpen;
        set => _leaveUnansweredRequestsOpen = value;
    }

    /// <summary>Whether the server stops reading requests, so the client's sends block once the buffers are full.</summary>
    public bool PauseReceiving
    {
        get => _pauseReceiving;
        set => _pauseReceiving = value;
    }

    public Channel<JsonObject> Requests { get; } = Channel.CreateUnbounded<JsonObject>();

    public static JsonObject CreateServerInfo(int schemaVersion, int minSupportedSchemaVersion) => new()
    {
        ["schema_version"] = schemaVersion,
        ["min_supported_schema_version"] = minSupportedSchemaVersion,
        ["sdk_version"] = "fake/1.0",
        ["wifi_credentials_set"] = false,
        ["thread_credentials_set"] = true,
        ["bluetooth_enabled"] = true
    };

    /// <summary>Starts a server with a connected controller, which the returned session disposes with the server.</summary>
    public static async Task<FakeMatterServerSession> StartAndConnectAsync(MatterServerOptions? options = null, bool useUnixSocket = false)
    {
        var server = await StartAsync(useUnixSocket);
        try
        {
            return new FakeMatterServerSession(server, await MatterServerController.ConnectAsync(server.Url, options));
        }
        catch
        {
            await server.DisposeAsync();
            throw;
        }
    }

    /// <summary>Starts a server on a loopback port, or on a Unix socket in the temporary directory.</summary>
    public static async Task<FakeMatterServer> StartAsync(bool useUnixSocket = false)
    {
        var unixSocketPath = useUnixSocket ? Path.Combine(Path.GetTempPath(), $"matter-{Guid.NewGuid():N}.sock") : null;
        var server = new FakeMatterServer { _unixSocketPath = unixSocketPath };
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options =>
        {
            if (unixSocketPath is null)
            {
                options.Listen(IPAddress.Loopback, 0);
            }
            else
            {
                options.ListenUnixSocket(unixSocketPath);
            }
        });

        var application = builder.Build();
        application.UseWebSockets();
        application.Map("/ws", context => server.HandleConnectionAsync(context));
        await application.StartAsync();

        server._application = application;
        server.Url = unixSocketPath is null
            ? new Uri(application.Services.GetRequiredService<IServer>().Features.GetRequiredFeature<IServerAddressesFeature>().Addresses
                .Single().Replace("http://", "ws://", StringComparison.Ordinal) + "/ws")
            : UnixSocketUrl.FromPath(unixSocketPath);
        return server;
    }

    public async Task SendEventAsync(string eventName, JsonNode? data)
    {
        var client = await _client.Task;
        await SendAsync(client, new JsonObject { ["event"] = eventName, ["data"] = data });
    }

    /// <summary>Sends a message as it is.</summary>
    public async Task SendRawAsync(string message, WebSocketMessageType messageType = WebSocketMessageType.Text)
    {
        var client = await _client.Task;
        await SendAsync(client, Encoding.UTF8.GetBytes(message), messageType);
    }

    /// <summary>
    /// Waits until a client has connected and, unless <see cref="ServerInfo"/> is null, the server information was sent;
    /// whether the client has read it is not known.
    /// </summary>
    public Task WaitForClientAsync() => _client.Task.WaitAsync(TestTimeouts.Default);

    /// <summary>Waits for the next request with the command, skipping others.</summary>
    public async Task<JsonObject> ReadRequestAsync(string command)
    {
        using var timeout = new CancellationTokenSource(TestTimeouts.Default);
        while (true)
        {
            var request = await Requests.Reader.ReadAsync(timeout.Token);
            if (request["command"]!.GetValue<string>() == command)
            {
                return request;
            }
        }
    }

    /// <summary>Answers a request that was left open with its <c>result</c>.</summary>
    public async Task AnswerAsync(JsonObject request, JsonNode? result)
    {
        var client = await _client.Task;
        await SendAsync(client, CreateResponse(request, result));
    }

    /// <summary>Closes the connection to the client from the server side.</summary>
    public void CloseClient() => _closeClient.TrySetResult();

    public async ValueTask DisposeAsync()
    {
        _closeClient.TrySetResult();
        await _application.DisposeAsync();
        if (_unixSocketPath is not null)
        {
            File.Delete(_unixSocketPath);
        }
    }

    private static JsonObject CreateResponse(JsonObject request, JsonNode? result) =>
        new() { ["message_id"] = request["message_id"]!.GetValue<string>(), ["result"] = result };

    private async Task HandleConnectionAsync(HttpContext context)
    {
        using var socket = await context.WebSockets.AcceptWebSocketAsync();
        if (ServerInfo is { } serverInfo)
        {
            await SendAsync(socket, Encoding.UTF8.GetBytes(serverInfo.ToJsonString(JsonSerializerOptions.Default)), ServerInfoMessageType);
        }

        _client.TrySetResult(socket);

        var receiveTask = ReceiveRequestsAsync(socket, context.RequestAborted);
        await Task.WhenAny(receiveTask, _closeClient.Task);
        if (_closeClient.Task.IsCompleted)
        {
            await CloseOutputAsync(socket);
        }

        // The socket is disposed only after the receive ended, when the client disconnects or the server stops.
        await receiveTask;
    }

    private async Task ReceiveRequestsAsync(WebSocket socket, CancellationToken cancellationToken)
    {
        var buffer = new byte[1024 * 1024];
        try
        {
            while (await ReceiveMessageAsync(socket, buffer, cancellationToken) is var length and >= 0)
            {
                var request = JsonNode.Parse(Encoding.UTF8.GetString(buffer, 0, length))!.AsObject();
                await Requests.Writer.WriteAsync(request, cancellationToken);
                await AnswerRequestAsync(socket, request);
            }
        }
        catch (Exception exception) when (exception is OperationCanceledException or WebSocketException)
        {
            // The client disconnected or the server stopped.
        }
    }

    /// <summary>Receives one message into the buffer; returns its length, or -1 when the client closed.</summary>
    private async Task<int> ReceiveMessageAsync(WebSocket socket, byte[] buffer, CancellationToken cancellationToken)
    {
        var length = 0;
        ValueWebSocketReceiveResult result;
        do
        {
            if (PauseReceiving)
            {
                // Ends when the client disconnects or the server stops.
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }

            if (length == buffer.Length)
            {
                throw new InvalidOperationException("The request exceeds the fake server's buffer.");
            }

            result = await socket.ReceiveAsync(buffer.AsMemory(length), cancellationToken);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                return -1;
            }

            length += result.Count;
        }
        while (!result.EndOfMessage);

        return length;
    }

    private async Task AnswerRequestAsync(WebSocket socket, JsonObject request)
    {
        JsonObject response;
        try
        {
            var result = Handler?.Invoke(request);
            if (result is null && LeaveUnansweredRequestsOpen)
            {
                return;
            }

            response = CreateResponse(request, result);
        }
        catch (FakeMatterServerErrorException error)
        {
            response = error.Response;
            response["message_id"] = request["message_id"]!.GetValue<string>();
        }

        await SendAsync(socket, response);
    }

    private Task SendAsync(WebSocket socket, JsonNode message) =>
        SendAsync(socket, Encoding.UTF8.GetBytes(message.ToJsonString(JsonSerializerOptions.Default)));

    private async Task SendAsync(WebSocket socket, byte[] bytes, WebSocketMessageType messageType = WebSocketMessageType.Text)
    {
        await _sendLock.WaitAsync();
        try
        {
            await socket.SendAsync(bytes, messageType, endOfMessage: true, CancellationToken.None);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    private async Task CloseOutputAsync(WebSocket socket)
    {
        await _sendLock.WaitAsync();
        try
        {
            if (socket.State == WebSocketState.Open)
            {
                await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "closed by test", CancellationToken.None);
            }
        }
        finally
        {
            _sendLock.Release();
        }
    }
}
