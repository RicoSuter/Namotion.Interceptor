namespace Namotion.Devices.Shelly.Scripts;

/// <summary>
/// An error a Shelly device returned for an RPC call.
/// </summary>
internal sealed class ShellyRpcException(string method, int code, string message) : Exception($"{method} failed: {message}")
{
    public string Method { get; } = method;

    public int Code { get; } = code;

    /// <summary>Gets a value indicating whether the device does not know the method, for example a firmware without scripts.</summary>
    public bool IsMethodNotFound => Code == ShellyRpcClient.MethodNotFoundCode;
}
