namespace Namotion.Devices.ZWave;

/// <summary>A change of one device's configuration, see <see cref="ZWaveHub.MergeDeviceConfigurationsAsync"/>.</summary>
/// <param name="Configuration">The new configuration; null or an empty one removes the current one.</param>
/// <param name="Version">
/// What <see cref="ZWaveHub.GetDeviceConfigurationVersion"/> returned before the current configuration was read for the
/// change, so that it does not apply to another device that got the node ID meanwhile.
/// </param>
public sealed record ZWaveDeviceConfigurationChange(ZWaveDeviceConfiguration? Configuration, long Version);
