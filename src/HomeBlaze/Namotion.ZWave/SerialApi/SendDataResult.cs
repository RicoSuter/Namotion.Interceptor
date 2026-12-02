namespace Namotion.ZWave.SerialApi;

/// <summary>
/// The outcome of SendData: whether the controller accepted it and, if so, the transmit status of its callback.
/// </summary>
internal readonly record struct SendDataResult(bool IsAccepted, ZWaveTransmitStatus TransmitStatus)
{
    public static SendDataResult NotAccepted => new(false, ZWaveTransmitStatus.Fail);
}
