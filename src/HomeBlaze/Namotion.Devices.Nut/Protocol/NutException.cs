namespace Namotion.Devices.Nut.Protocol;

/// <summary>
/// The server answered a request with <c>ERR &lt;code&gt;</c>, for example <c>DATA-STALE</c> or <c>ACCESS-DENIED</c>.
/// </summary>
#pragma warning disable S3871 // Internal on purpose: only the protocol client and the connection loop of this library use it.
internal sealed class NutException(string code) : Exception($"The NUT server replied with error '{code}'.")
{
    public string Code { get; } = code;
}
#pragma warning restore S3871
