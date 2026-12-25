namespace Namotion.ZWave.Diagnostics;

/// <summary>
/// The strength of a received signal as a controller reports it: a value in dBm, or one of two special values for a
/// saturated receiver and for no signal. "Not available" is not a value, it is a null <see cref="ZWaveRssi"/>.
/// </summary>
/// <param name="Value">The raw signed byte: -128 to 124 is dBm, 126 is a saturated receiver, 125 is no signal detected.</param>
public readonly record struct ZWaveRssi(sbyte Value)
{
    private const sbyte NoSignalDetected = 125;
    private const sbyte ReceiverSaturated = 126;

    /// <summary>Gets the signal strength in dBm; null when the receiver was saturated or detected no signal.</summary>
    public int? Dbm => Value is NoSignalDetected or ReceiverSaturated ? null : Value;

    /// <summary>Gets whether the receiver was saturated: the signal is stronger than it can measure.</summary>
    public bool IsReceiverSaturated => Value == ReceiverSaturated;

    /// <summary>Gets whether the receiver detected no signal.</summary>
    public bool IsNoSignalDetected => Value == NoSignalDetected;

    /// <inheritdoc />
    public override string ToString() => Value switch
    {
        ReceiverSaturated => "Receiver saturated",
        NoSignalDetected => "No signal detected",
        _ => $"{Value} dBm"
    };
}
