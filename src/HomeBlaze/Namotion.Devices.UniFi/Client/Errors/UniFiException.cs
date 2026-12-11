namespace Namotion.Devices.UniFi.Client.Errors;

/// <summary>
/// A request to the console failed in a way the console answered or the response could not be read. Never carries the API key.
/// </summary>
public abstract class UniFiException : Exception
{
    private protected UniFiException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}
