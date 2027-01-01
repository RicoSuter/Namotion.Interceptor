using System.Buffers;
using System.Net;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Namotion.Devices.Shelly.Authentication;
using Namotion.Devices.Shelly.Bluetooth;

namespace Namotion.Devices.Shelly.Status;

/// <summary>
/// WebSocket client for real-time push updates from Shelly Gen2 devices.
/// Runs as a managed task alongside the polling loop.
/// </summary>
internal sealed class ShellyWebSocketClient
{
    // Firmware 2.x does not unescape \u escapes in the nonce, and its base64 nonces often contain '+', which the default
    // encoder escapes as \u002B: the device would reject the login. The frame is never embedded in HTML.
    private static readonly JsonWriterOptions FrameWriterOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly ShellyDevice _device;
    private readonly ILogger _logger;
    private readonly TimeSpan _reconnectDelay;

    public ShellyWebSocketClient(ShellyDevice device, ILogger logger, TimeSpan? reconnectDelay = null)
    {
        _device = device;
        _logger = logger;
        _reconnectDelay = reconnectDelay ?? TimeSpan.FromSeconds(30);
    }

    /// <summary>
    /// Keeps a WebSocket to the host of the given authentication open until it is canceled.
    /// </summary>
    public async Task RunAsync(ShellyAuthentication authentication, CancellationToken cancellationToken)
    {
        var buffer = new byte[32 * 1024];

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                // While HTTP is refused, the WebSocket would only add failures or take up a challenge.
                var isProbe = false;
                var refusal = authentication.HttpPause.Rejection
                    ?? (authentication.HttpPause.Remaining > TimeSpan.Zero
                        ? new ShellyAuthenticationException(ShellyAuthenticationException.ThrottledMessage, HttpStatusCode.TooManyRequests)
                        : authentication.WebSocketPause.TryEnter(ShellyRequestKind.Poll, out isProbe));

                if (refusal is null)
                {
                    await RunConnectionAsync(authentication, isProbe, buffer, cancellationToken);
                    SetState(isConnected: false, "The device closed the WebSocket connection.");
                }
                else
                {
                    SetState(isConnected: false, refusal.Message);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (ShellyAuthenticationException exception)
            {
                _logger.LogWarning(exception, "WebSocket of {HostAddress} could not authenticate", authentication.HostAddress);
                SetState(isConnected: false, exception.Message);
            }
            catch (Exception exception)
            {
                _logger.LogDebug(exception, "WebSocket disconnected from {HostAddress}", authentication.HostAddress);
                SetState(isConnected: false, exception.Message);
            }

            if (!cancellationToken.IsCancellationRequested)
            {
                await Task.Delay(_reconnectDelay, cancellationToken);
            }
        }
    }

    private async Task RunConnectionAsync(
        ShellyAuthentication authentication, bool isProbe, byte[] buffer, CancellationToken cancellationToken)
    {
        // Its own handler follows redirects, so another host could get the answer to its challenge.
        using var webSocket = new ClientWebSocket();
        await webSocket.ConnectAsync(new Uri($"ws://{authentication.HostAddress}/rpc"), authentication.Client, cancellationToken);

        _logger.LogDebug("WebSocket connected to {HostAddress}", authentication.HostAddress);

        // Request full status on connect
        await SendStatusRequestAsync(webSocket, authentication, null, cancellationToken);
        await ReceiveLoopAsync(webSocket, authentication, isProbe, buffer, cancellationToken);
    }

    private async Task SendStatusRequestAsync(
        ClientWebSocket webSocket, ShellyAuthentication authentication, ShellyChallenge? challenge, CancellationToken cancellationToken)
    {
        var request = new JsonObject
        {
            ["id"] = challenge is null ? 1 : 2,
            ["src"] = _device.ClientName,
            ["method"] = "Shelly.GetStatus",
            ["params"] = new JsonObject()
        };

        if (challenge is not null)
            request["auth"] = authentication.CreateWebSocketFrame(challenge);

        var frame = new ArrayBufferWriter<byte>(512);
        using (var writer = new Utf8JsonWriter(frame, FrameWriterOptions))
        {
            request.WriteTo(writer);
        }

        await webSocket.SendAsync(frame.WrittenMemory, WebSocketMessageType.Text, true, cancellationToken);
    }

    private async Task ReceiveLoopAsync(
        ClientWebSocket webSocket, ShellyAuthentication authentication, bool isProbe, byte[] buffer, CancellationToken cancellationToken)
    {
        using var messageBuffer = new MemoryStream();

        // Not derived from the ID of a response, which the device controls: it could have any number of challenges answered.
        var hasAnsweredChallenge = false;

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

            if (messageBuffer.Length == 0 ||
                HandleMessage(messageBuffer.GetBuffer().AsMemory(0, (int)messageBuffer.Length)) is not { } response ||
                !authentication.HasPassword)
            {
                continue;
            }

            switch (response.ErrorCode)
            {
                case null:
                    authentication.WebSocketPause.ReportAccepted(isProbe);
                    break;

                case (int)HttpStatusCode.TooManyRequests:
                    throw authentication.WebSocketPause.Start(
                        ShellyAuthenticationException.ThrottledMessage, isProbe, HttpStatusCode.TooManyRequests);

                case (int)HttpStatusCode.Unauthorized when hasAnsweredChallenge:
                    throw authentication.WebSocketPause.Start(ShellyAuthenticationException.PasswordRejectedMessage, isProbe);

                case (int)HttpStatusCode.Unauthorized:
                    var challenge = ShellyChallenge.ParseMessage(response.ErrorMessage)
                        ?? throw authentication.WebSocketPause.Start(ShellyAuthenticationException.UnsupportedChallengeMessage, isProbe);

                    // The request only reads, so it can be sent again.
                    hasAnsweredChallenge = true;
                    await SendStatusRequestAsync(webSocket, authentication, challenge, cancellationToken);
                    break;
            }
        }
    }

    private void SetState(bool isConnected, string? message)
    {
        _device.IsWebSocketConnected = isConnected;
        _device.WebSocketStatusMessage = message;
    }

    /// <summary>
    /// Applies a notification or the result of a request.
    /// </summary>
    /// <returns>The error code and message of a response, both empty when it succeeded, or <c>null</c> for any other message.</returns>
    internal (int? ErrorCode, string ErrorMessage)? HandleMessage(ReadOnlyMemory<byte> utf8Json)
    {
        try
        {
            using var document = JsonDocument.Parse(utf8Json);
            var root = document.RootElement;
            var hasMethod = root.TryGetProperty("method", out var method) && method.ValueKind == JsonValueKind.String;

            if (hasMethod && method.ValueEquals("NotifyStatus"u8))
            {
                if (root.TryGetProperty("params", out var paramsElement))
                    _device.StatusMapper.Apply(paramsElement, isPartialUpdate: true);
            }
            else if (hasMethod && method.ValueEquals("NotifyEvent"u8))
            {
                if (root.TryGetProperty("params", out var paramsElement))
                    HandleEvents(paramsElement);
            }
            else if (root.TryGetProperty("result", out var resultElement))
            {
                _device.StatusMapper.Apply(resultElement);
                SetState(isConnected: true, null);
                return (null, string.Empty);
            }
            else if (root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object &&
                error.TryGetProperty("code", out var codeElement) && codeElement.ValueKind == JsonValueKind.Number &&
                codeElement.TryGetInt32(out var code))
            {
                var message = error.TryGetProperty("message", out var messageElement) && messageElement.ValueKind == JsonValueKind.String
                    ? messageElement.GetString()
                    : null;
                return (code, message ?? string.Empty);
            }
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Failed to parse WebSocket message from {HostAddress}", _device.HostAddress);
        }

        return null;
    }

    private void HandleEvents(JsonElement parameters)
    {
        if (parameters.ValueKind != JsonValueKind.Object || !parameters.TryGetProperty("events", out var events) || events.ValueKind != JsonValueKind.Array)
            return;

        foreach (var entry in events.EnumerateArray())
        {
            // Any script counts: the event name is HomeBlaze's own, and the id of the managed relay is unknown until the
            // first synchronization after a connect.
            if (entry.ValueKind == JsonValueKind.Object &&
                entry.TryGetProperty("event", out var eventName) && eventName.ValueKind == JsonValueKind.String &&
                eventName.ValueEquals(ShellyBluetoothRelay.EventName) &&
                entry.TryGetProperty("component", out var component) && component.ValueKind == JsonValueKind.String &&
                IsScriptComponent(component) &&
                entry.TryGetProperty("data", out var data))
            {
                _device.BluetoothRelay.Receive(data);
            }
        }
    }

    private static bool IsScriptComponent(JsonElement component)
    {
        // The raw value includes the opening quote. Compared without allocating a string; only an escaped character, which a
        // device does not send, needs the unescaped value.
        var rawValue = JsonMarshal.GetRawUtf8Value(component);
        if (rawValue.StartsWith("\"script:"u8))
            return true;

        return rawValue.Contains((byte)'\\') && component.GetString()!.StartsWith("script:", StringComparison.Ordinal);
    }
}
