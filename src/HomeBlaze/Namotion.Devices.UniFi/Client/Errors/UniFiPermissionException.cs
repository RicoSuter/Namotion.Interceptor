namespace Namotion.Devices.UniFi.Client.Errors;

/// <summary>
/// The API key is not allowed to read an endpoint (403).
/// </summary>
public sealed class UniFiPermissionException : UniFiException
{
    internal UniFiPermissionException(string endpoint, Exception? innerException = null)
        : base($"The API key is not allowed to read '{endpoint}' on the UniFi console.", innerException)
    {
        Endpoint = endpoint;
    }

    public string Endpoint { get; }
}
