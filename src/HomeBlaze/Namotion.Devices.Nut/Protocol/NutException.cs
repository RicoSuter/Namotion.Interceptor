namespace Namotion.Devices.Nut.Protocol;

/// <summary>
/// The server answered a request with <c>ERR &lt;code&gt;</c>, for example <c>DATA-STALE</c> or <c>ACCESS-DENIED</c>.
/// </summary>
internal sealed class NutException(string code) : InvalidOperationException($"The NUT server replied with error '{code}'.")
{
    public string Code { get; } = code;
}
