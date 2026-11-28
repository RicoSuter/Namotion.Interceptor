namespace Namotion.ZWave.CommandClasses;

/// <summary>
/// The encapsulations a command was received through.
/// </summary>
[Flags]
public enum ZWaveEncapsulationLayers
{
    /// <summary>Received without encapsulation.</summary>
    None = 0,

    /// <summary>CRC-16 encapsulation with a verified checksum.</summary>
    Crc16 = 1,

    /// <summary>Multi Channel encapsulation, whose source endpoint is the endpoint, or Multi Instance encapsulation (Multi Channel version 1), whose instance is the endpoint.</summary>
    MultiChannel = 2,

    /// <summary>One of several commands of a Multi Command encapsulation.</summary>
    MultiCommand = 4,

    /// <summary>Supervision Get; the sender expects a Supervision Report.</summary>
    Supervision = 8
}
