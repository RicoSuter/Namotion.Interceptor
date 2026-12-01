using System.Net;

namespace Namotion.Devices.Shelly.Authentication;

/// <summary>
/// The empty content of a request that must be sent at most once.
/// </summary>
/// <remarks>
/// Without content, .NET silently sends a request again when the connection closes before the response, even on a new
/// connection. That could repeat a command that the device has executed, or a count, which the device rejects like a wrong
/// password. It never does so once it started to send content.
/// </remarks>
internal sealed class ShellyRequestContent(Func<bool>? isSuperseded) : HttpContent
{
    // Called when the request has its connection, which can take seconds, and before any of its bytes is sent.
    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
    {
        if (isSuperseded?.Invoke() == true)
            throw new ShellyAuthenticationException(ShellyAuthenticationException.SupersededMessage);

        return Task.CompletedTask;
    }

    protected override bool TryComputeLength(out long length)
    {
        length = 0;
        return true;
    }
}
