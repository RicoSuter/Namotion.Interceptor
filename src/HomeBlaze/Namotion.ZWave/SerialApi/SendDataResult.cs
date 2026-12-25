using Namotion.ZWave.Diagnostics;

namespace Namotion.ZWave.SerialApi;

/// <summary>
/// The outcome of SendData: whether the controller accepted it and, if so, the transmit status of its callback and
/// the transmit report when the callback carries one.
/// </summary>
internal readonly record struct SendDataResult(bool IsAccepted, ZWaveTransmitStatus TransmitStatus, TransmitReport? Report = null)
{
    public static SendDataResult NotAccepted => new(false, ZWaveTransmitStatus.Fail);
}
