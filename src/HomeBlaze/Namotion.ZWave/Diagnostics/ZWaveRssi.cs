namespace Namotion.ZWave.Diagnostics;

/// <summary>
/// The strength of a received signal as a controller reports it: a value in dBm, or one of two special values for a
/// saturated receiver and for no signal. A report that has no value gives a null <see cref="ZWaveRssi"/>.
/// </summary>
/// <param name="Value">
/// The raw signed byte: -128 to 10 is dBm, 126 is a saturated receiver, 125 is no signal detected, 127 is not available.
/// A report's 11 to 124, which a controller cannot receive, and 127 are read as no value.
/// </param>
public readonly record struct ZWaveRssi(sbyte Value)
{
    private const sbyte NoSignalDetected = 125;
    private const sbyte ReceiverSaturated = 126;
    private const sbyte NotAvailable = 127;

    /// <summary>Gets the signal strength in dBm; null when the receiver was saturated, detected no signal or the value is not available.</summary>
    public int? Dbm => Value is NoSignalDetected or ReceiverSaturated or NotAvailable ? null : Value;

    /// <summary>Gets whether the receiver was saturated: the signal is stronger than it can measure.</summary>
    public bool IsReceiverSaturated => Value == ReceiverSaturated;

    /// <summary>Gets whether the receiver detected no signal.</summary>
    public bool IsNoSignalDetected => Value == NoSignalDetected;

    /// <inheritdoc />
    public override string ToString() => Value switch
    {
        ReceiverSaturated => "Receiver saturated",
        NoSignalDetected => "No signal detected",
        NotAvailable => "Not available",
        _ => $"{Value} dBm"
    };
}
