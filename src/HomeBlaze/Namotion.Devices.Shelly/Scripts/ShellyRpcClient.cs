using System.Buffers;
using System.Net;
using System.Text.Json;
using System.Text.Encodings.Web;
using System.Text.Json.Nodes;
using Namotion.Devices.Shelly.Authentication;

namespace Namotion.Devices.Shelly.Scripts;

/// <summary>
/// Calls Gen2+ RPC methods with a JSON-RPC body over <c>POST http://{host}/rpc</c>, authenticated with the password of the
/// device when one is set. An instance serves one caller at a time.
/// </summary>
internal sealed class ShellyRpcClient(ShellyAuthentication authentication, HttpClient openClient)
{
    /// <summary>The error code a device returns for an unknown method ("No handler for ...").</summary>
    internal const int MethodNotFoundCode = 404;

    // The body is never embedded in HTML, and the relaxed escaping matches Shelly's own upload tool (a quote goes out as \" not \u0022).
    private static readonly JsonWriterOptions WriterOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly ArrayBufferWriter<byte> _body = new();
    private int _nextRequestId;

    /// <returns>A copy of the <c>result</c> element, or an undefined element when the response has none.</returns>
    /// <exception cref="ShellyRpcException">The device returned an error object or HTTP 404.</exception>
    /// <exception cref="ShellyAuthenticationException">The device did not execute the call because of its authentication.</exception>
    /// <exception cref="HttpRequestException">The device returned another non-success status.</exception>
    public async Task<JsonElement> CallAsync(string method, JsonObject? parameters, CancellationToken cancellationToken)
    {
        var request = new JsonObject
        {
            ["id"] = ++_nextRequestId,
            ["method"] = method
        };
        if (parameters != null)
            request["params"] = parameters;

        _body.ResetWrittenCount();
        using (var writer = new Utf8JsonWriter(_body, WriterOptions))
        {
            request.WriteTo(writer);
        }

        using var response = await authentication.SendRpcAsync(openClient, _body.WrittenMemory, GetKind(method), cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new ShellyRpcException(method, MethodNotFoundCode, $"No handler for {method}");

        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var root = document.RootElement;

        if (root.TryGetProperty("error", out var error))
        {
            var code = 0;
            if (error.TryGetProperty("code", out var codeElement) && codeElement.ValueKind == JsonValueKind.Number)
                codeElement.TryGetInt32(out code);
            var message = error.TryGetProperty("message", out var messageElement) && messageElement.ValueKind == JsonValueKind.String
                ? messageElement.GetString()
                : null;
            throw new ShellyRpcException(method, code, message ?? $"error code {code}");
        }

        return root.TryGetProperty("result", out var result) ? result.Clone() : default;
    }

    /// <summary>Gets the kind of a method: a poll when its name after the component is <c>Get...</c> or <c>List...</c>.</summary>
    internal static ShellyRequestKind GetKind(string method)
    {
        var name = method.AsSpan(method.IndexOf('.') + 1);
        return name.StartsWith("Get", StringComparison.Ordinal) || name.StartsWith("List", StringComparison.Ordinal)
            ? ShellyRequestKind.Poll
            : ShellyRequestKind.Command;
    }
}
