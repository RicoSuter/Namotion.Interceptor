using System.Text.RegularExpressions;

namespace Namotion.Devices.Shelly.Tests.Testing;

/// <summary>
/// A request as it arrived on the wire, with the raw request target and its body.
/// </summary>
internal sealed record FakeShellyRequest(string Method, string Target, IReadOnlyDictionary<string, string> Headers, string Body = "")
{
    public bool IsRpc => Method == "POST" && Target == "/rpc";

    public string? Authorization => Headers.GetValueOrDefault("Authorization");

    public string? Nonce => Authorization is { } authorization ? Regex.Match(authorization, "nonce=\"([^\"]+)\"").Groups[1].Value : null;

    public bool IsWebSocketUpgrade => Headers.ContainsKey("Sec-WebSocket-Key");

    public bool IsCommand =>
        Target.StartsWith("/rpc/Switch.", StringComparison.Ordinal) ||
        Target.StartsWith("/rpc/Cover.", StringComparison.Ordinal);
}
