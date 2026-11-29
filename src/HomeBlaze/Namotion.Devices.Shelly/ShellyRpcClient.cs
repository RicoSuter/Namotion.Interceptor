using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Namotion.Devices.Shelly;

/// <summary>
/// Calls Gen2+ RPC methods with a JSON-RPC body over <c>POST http://{host}/rpc</c>.
/// </summary>
internal sealed class ShellyRpcClient(HttpClient client, string hostAddress)
{
    /// <summary>The error code a device returns for an unknown method ("No handler for ...").</summary>
    internal const int MethodNotFoundCode = 404;

    private int _nextRequestId;

    /// <returns>A copy of the <c>result</c> element, or an undefined element when the response has none.</returns>
    /// <exception cref="ShellyRpcException">The device returned an error object or HTTP 404.</exception>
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

        using var content = new StringContent(request.ToJsonString(), Encoding.UTF8, "application/json");
        using var response = await client.PostAsync($"http://{hostAddress}/rpc", content, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new ShellyRpcException(method, MethodNotFoundCode, $"No handler for {method}");

        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var root = document.RootElement;

        if (root.TryGetProperty("error", out var error))
        {
            var code = error.TryGetProperty("code", out var codeElement) && codeElement.ValueKind == JsonValueKind.Number
                ? codeElement.GetInt32()
                : 0;
            var message = error.TryGetProperty("message", out var messageElement) && messageElement.ValueKind == JsonValueKind.String
                ? messageElement.GetString()
                : null;
            throw new ShellyRpcException(method, code, message ?? $"error code {code}");
        }

        return root.TryGetProperty("result", out var result) ? result.Clone() : default;
    }
}
