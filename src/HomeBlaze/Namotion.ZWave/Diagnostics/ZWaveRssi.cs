using System.Globalization;

namespace Namotion.ZWave.Diagnostics;

/// <summary>
/// The strength of a received signal as a controller reports it: a value in dBm, or one of two special values for a
/// saturated receiver and for no signal. A report that has no value gives a null <see cref="ZWaveRssi"/>.
/// </summary>
/// <param name="Value">
/// The raw signed byte: -128 to 10 is dBm, 126 is a saturated receiver, 125 is no signal detected, and 127 is not
/// available, as are 11 to 124, which a controller cannot receive. A report's 127 and 11 to 124 are read as no value.
/// </param>
public readonly record struct ZWaveRssi(sbyte Value)
{
    private const sbyte MaximumDbm = 10;
    private const sbyte NoSignalDetected = 125;
    private const sbyte ReceiverSaturated = 126;

    // The texts of -128 to 10 dBm, so that ToString allocates nothing.
    private static readonly string[] DbmTexts = CreateDbmTexts();

    /// <summary>Gets the signal strength in dBm; null when the receiver was saturated, detected no signal or the value is not available.</summary>
    public int? Dbm => Value <= MaximumDbm ? Value : null;

    /// <summary>Gets whether the receiver was saturated: the signal is stronger than it can measure.</summary>
    public bool IsReceiverSaturated => Value == ReceiverSaturated;

    /// <summary>Gets whether the receiver detected no signal.</summary>
    public bool IsNoSignalDetected => Value == NoSignalDetected;

    /// <summary>Returns the value in dBm, such as "-71 dBm", or "Receiver saturated", "No signal detected" or "Not available".</summary>
    public override string ToString() => Value switch
    {
        <= MaximumDbm => DbmTexts[Value - sbyte.MinValue],
        ReceiverSaturated => "Receiver saturated",
        NoSignalDetected => "No signal detected",
        _ => "Not available"
    };

    private static string[] CreateDbmTexts()
    {
        var texts = new string[MaximumDbm - sbyte.MinValue + 1];
        for (var index = 0; index < texts.Length; index++)
        {
            texts[index] = (index + sbyte.MinValue).ToString(CultureInfo.InvariantCulture) + " dBm";
        }

        return texts;
    }
}
