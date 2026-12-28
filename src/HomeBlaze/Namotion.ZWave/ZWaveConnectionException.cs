namespace Namotion.ZWave;

/// <summary>
/// The connection to the controller could not be opened, failed or was closed; an instance that reports it cannot be
/// used anymore.
/// </summary>
public sealed class ZWaveConnectionException : ZWaveException
{
    public ZWaveConnectionException()
    {
    }

    public ZWaveConnectionException(string message)
        : base(message)
    {
    }

    public ZWaveConnectionException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
