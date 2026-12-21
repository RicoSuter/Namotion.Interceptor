namespace Namotion.Devices.Shelly.Scripts;

/// <summary>
/// A script on a Shelly device as <c>Script.List</c> returns it.
/// </summary>
/// <param name="Id">The script id on the device.</param>
/// <param name="Name">The script name, empty when it has none.</param>
/// <param name="IsEnabled">Whether the script runs on startup.</param>
/// <param name="IsRunning">Whether the script runs.</param>
internal sealed record ShellyDeviceScript(int Id, string Name, bool IsEnabled, bool IsRunning);
