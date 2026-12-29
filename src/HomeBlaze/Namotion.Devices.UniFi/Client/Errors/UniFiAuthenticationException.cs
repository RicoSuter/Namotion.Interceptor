namespace Namotion.Devices.UniFi.Client.Errors;

/// <summary>
/// The console rejected the API key (401).
/// </summary>
public sealed class UniFiAuthenticationException : UniFiException
{
    internal UniFiAuthenticationException(Exception? innerException = null)
        : base("The UniFi console rejected the API key. Check that the key exists and has not been revoked.", innerException)
    {
    }
}
