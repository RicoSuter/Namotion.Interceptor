namespace Namotion.ZWave;

/// <summary>
/// A command reached the controller but not the node: the controller reported a <see cref="TransmitStatus"/> other than
/// <see cref="ZWaveTransmitStatus.Ok"/> for its last attempt.
/// </summary>
public sealed class ZWaveTransmitException : ZWaveException
{
    public ZWaveTransmitException(ZWaveTransmitStatus transmitStatus, string message)
        : base(message)
    {
        TransmitStatus = transmitStatus;
    }

    /// <summary>Gets the transmit status of the last attempt.</summary>
    public ZWaveTransmitStatus TransmitStatus { get; }
}
