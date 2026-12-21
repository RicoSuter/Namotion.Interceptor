using System.Net;
using System.Net.Http.Headers;

namespace Namotion.Devices.Shelly.Authentication;

/// <summary>
/// The content of a request that must be sent at most once: empty for a GET request, the JSON-RPC body for a POST.
/// </summary>
/// <remarks>
/// Without content, .NET silently sends a request again when the connection closes before the response, even on a new
/// connection. That could repeat a command that the device has executed, or a count, which the device rejects like a wrong
/// password. It never does so once it started to send content.
/// </remarks>
internal sealed class ShellyRequestContent : HttpContent
{
    private readonly Func<ShellyAuthenticationException?> _getRefusal;
    private readonly ReadOnlyMemory<byte> _body;

    public ShellyRequestContent(Func<ShellyAuthenticationException?> getRefusal, ReadOnlyMemory<byte> body = default)
    {
        _getRefusal = getRefusal;
        _body = body;
        if (!body.IsEmpty)
            Headers.ContentType = new MediaTypeHeaderValue("application/json");
    }

    // Called when the request has its connection, which can take seconds, and before any of its bytes is sent.
    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
        SerializeToStreamAsync(stream, context, CancellationToken.None);

    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken)
    {
        if (_getRefusal() is { } refusal)
            throw refusal;

        return _body.IsEmpty ? Task.CompletedTask : stream.WriteAsync(_body, cancellationToken).AsTask();
    }

    protected override bool TryComputeLength(out long length)
    {
        length = _body.Length;
        return true;
    }
}
