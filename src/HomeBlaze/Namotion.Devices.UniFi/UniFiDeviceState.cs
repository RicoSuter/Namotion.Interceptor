namespace Namotion.Devices.UniFi;

/// <summary>
/// The state of a UniFi device as the console reports it.
/// </summary>
public enum UniFiDeviceState
{
    Online,
    Offline,
    PendingAdoption,
    Updating,
    GettingReady,
    Adopting,
    Deleting,
    ConnectionInterrupted,
    Isolated,
    IncorrectTopology
}
