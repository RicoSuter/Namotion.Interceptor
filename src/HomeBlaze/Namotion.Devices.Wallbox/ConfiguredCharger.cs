namespace Namotion.Devices.Wallbox;

/// <summary>
/// A serial number and the count of its changes, so that a former charger differs from the same one configured again.
/// </summary>
internal sealed record ConfiguredCharger(long Generation, string SerialNumber);
