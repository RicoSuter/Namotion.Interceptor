namespace Namotion.Devices.Shelly.Status;

/// <summary>
/// A virtual number component read from Shelly.GetComponents.
/// </summary>
internal readonly record struct ShellyVirtualNumber(string? Name, decimal? Value);
