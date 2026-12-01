using System.Net;
using System.Net.WebSockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Namotion.Devices.Shelly.Authentication;
using Namotion.Devices.Shelly.Model;

namespace Namotion.Devices.Shelly;

/// <summary>
/// WebSocket client for real-time push updates from Shelly Gen2 devices.
/// Runs as a managed task alongside the polling loop.
/// </summary>
internal sealed class ShellyWebSocketClient : IDisposable
{
    private const int RequestId = 1;
    private const int AuthenticatedRequestId = 2;

    private readonly ShellyDevice _device;
    private readonly ILogger _logger;
    private readonly TimeSpan _reconnectDelay;

    private ClientWebSocket? _webSocket;

    public ShellyWebSocketClient(ShellyDevice device, ILogger logger, TimeSpan? reconnectDelay = null)
    {
        _device = device;
        _logger = logger;
        _reconnectDelay = reconnectDelay ?? TimeSpan.FromSeconds(30);
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var buffer = new byte[32 * 1024];

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                // A password that HTTP found to be wrong is not tried here too.
                var authentication = _device.GetAuthentication();
                if (authentication.HttpPause.Remaining == TimeSpan.Zero && authentication.WebSocketPause.Remaining == TimeSpan.Zero)
                {
                    await RunConnectionAsync(authentication, buffer, cancellationToken);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (ShellyAuthenticationException exception)
            {
                _logger.LogWarning(exception, "WebSocket of {HostAddress} could not authenticate", _device.HostAddress);
            }
            catch (Exception exception)
            {
                _logger.LogDebug(exception, "WebSocket disconnected from {HostAddress}", _device.HostAddress);
            }

            if (!cancellationToken.IsCancellationRequested)
            {
                await Task.Delay(_reconnectDelay, cancellationToken);
            }
        }
    }

    private async Task RunConnectionAsync(ShellyAuthentication authentication, byte[] buffer, CancellationToken cancellationToken)
    {
        _webSocket?.Dispose();
        _webSocket = new ClientWebSocket();
        try
        {
            await _webSocket.ConnectAsync(new Uri($"ws://{authentication.HostAddress}/rpc"), cancellationToken);

            _logger.LogDebug("WebSocket connected to {HostAddress}", authentication.HostAddress);

            // Request full status on connect
            await SendStatusRequestAsync(_webSocket, RequestId, authentication, null, cancellationToken);
            await ReceiveLoopAsync(_webSocket, authentication, buffer, cancellationToken);
        }
        finally
        {
            // Not left open during the delay before the next connection, where the device would keep serving it.
            _webSocket.Dispose();
        }
    }

    private static async Task SendStatusRequestAsync(
        ClientWebSocket webSocket, int id, ShellyAuthentication authentication, ShellyChallenge? challenge, CancellationToken cancellationToken)
    {
        var request = new JsonObject
        {
            ["id"] = id,
            ["src"] = $"HomeBlaze:{authentication.HostAddress}",
            ["method"] = "Shelly.GetStatus",
            ["params"] = new JsonObject()
        };

        if (challenge is not null)
            request["auth"] = authentication.CreateWebSocketFrame(challenge);

        await webSocket.SendAsync(
            JsonSerializer.SerializeToUtf8Bytes(request), WebSocketMessageType.Text, true, cancellationToken);
    }

    private async Task ReceiveLoopAsync(
        ClientWebSocket webSocket, ShellyAuthentication authentication, byte[] buffer, CancellationToken cancellationToken)
    {
        using var messageBuffer = new MemoryStream();

        while (webSocket.State == WebSocketState.Open && !cancellationToken.IsCancellationRequested)
        {
            messageBuffer.SetLength(0);

            WebSocketReceiveResult result;
            do
            {
                result = await webSocket.ReceiveAsync(buffer, cancellationToken);
                if (result.MessageType == WebSocketMessageType.Close)
                    return;

                messageBuffer.Write(buffer, 0, result.Count);
            }
            while (!result.EndOfMessage);

            if (messageBuffer.Length > 0)
            {
                var message = HandleMessage(messageBuffer.GetBuffer().AsMemory(0, (int)messageBuffer.Length));
                if (authentication.HasPassword && message is { } response)
                {
                    await HandleResponseAsync(webSocket, authentication, response, cancellationToken);
                }
            }
        }
    }

    /// <summary>
    /// Answers the challenge to the first request. The status request only reads, so it can be sent again.
    /// </summary>
    private static async Task HandleResponseAsync(
        ClientWebSocket webSocket, ShellyAuthentication authentication, ShellyRpcResponse response, CancellationToken cancellationToken)
    {
        switch (response.ErrorCode)
        {
            case null:
                authentication.WebSocketPause.ReportAccepted();
                break;

            case (int)HttpStatusCode.TooManyRequests:
                throw StartPause(authentication, ShellyAuthenticationException.ThrottledMessage, HttpStatusCode.TooManyRequests);

            case (int)HttpStatusCode.Unauthorized:
                var challenge = ShellyChallenge.ParseMessage(response.ErrorMessage ?? string.Empty)
                    ?? throw StartPause(authentication, ShellyAuthenticationException.UnsupportedChallengeMessage, HttpStatusCode.Unauthorized);

                if (response.Id == RequestId)
                {
                    // HTTP can have found out meanwhile that the password is wrong.
                    authentication.HttpPause.ThrowIfActive(isCommand: false);
                    await SendStatusRequestAsync(webSocket, AuthenticatedRequestId, authentication, challenge, cancellationToken);
                    break;
                }

                throw challenge.IsStale
                    ? new ShellyAuthenticationException(ShellyAuthenticationException.StaleMessage, HttpStatusCode.Unauthorized)
                    : StartPause(authentication, ShellyAuthenticationException.PasswordRejectedMessage, HttpStatusCode.Unauthorized);
        }
    }

    private static ShellyAuthenticationException StartPause(
        ShellyAuthentication authentication, string message, HttpStatusCode statusCode) =>
        authentication.WebSocketPause.Start(new ShellyAuthenticationException(message, statusCode));

    /// <summary>
    /// Applies a notification or the result of a request.
    /// </summary>
    /// <returns>The response to a request of this client, or <c>null</c> for any other message.</returns>
    private ShellyRpcResponse? HandleMessage(ReadOnlyMemory<byte> utf8Json)
    {
        try
        {
            using var document = JsonDocument.Parse(utf8Json);
            var root = document.RootElement;

            if (root.TryGetProperty("method", out var method) &&
                method.GetString() == "NotifyStatus")
            {
                if (root.TryGetProperty("params", out var paramsElement))
                    _device.ParseStatusComponents(paramsElement, isPartialUpdate: true);
            }
            else if (root.TryGetProperty("result", out var resultElement))
            {
                _device.ParseStatusComponents(resultElement);
                return new ShellyRpcResponse(GetId(root), null, null);
            }
            else if (root.TryGetProperty("error", out var error) && GetId(root) is RequestId or AuthenticatedRequestId)
            {
                return error.Deserialize<ShellyRpcError>() is { } rpcError
                    ? new ShellyRpcResponse(GetId(root), rpcError.Code, rpcError.Message)
                    : null;
            }
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Failed to parse WebSocket message from {HostAddress}", _device.HostAddress);
        }

        return null;
    }

    private static int GetId(JsonElement root) =>
        root.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.Number && id.TryGetInt32(out var value) ? value : 0;

    public void Dispose()
    {
        try
        {
            _webSocket?.Dispose();
        }
        catch
        {
            // Ignore errors during disposal
        }

        _webSocket = null;
    }

    private readonly record struct ShellyRpcResponse(int Id, int? ErrorCode, string? ErrorMessage);
}
