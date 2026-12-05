namespace Namotion.ZWave.CommandClasses;

/// <remarks>
/// <see cref="Checksum"/> is the checksum of a received frame, which <see cref="ZWaveEncapsulation.Decode(ReadOnlySpan{byte})"/>
/// verifies; encoding writes it as it is and does not compute it.
/// </remarks>
public sealed partial record Crc16Encap;
