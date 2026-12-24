namespace Namotion.Devices.UniFi.Model;

// MacAddress: upper case with colons. Kind: null when this poll cannot tell it, which keeps the kind the device had.
// Temperature, AvailableFirmwareVersion: from the internal API, null when its request failed in this poll.
internal sealed record DeviceInfo(
    string Id,
    string MacAddress,
    string? IpAddress,
    string? Name,
    string? Model,
    UniFiDeviceKind? Kind,
    UniFiDeviceState? State,
    bool IsConnected,
    string? FirmwareVersion,
    bool? IsFirmwareUpdatable,
    string? UplinkDeviceId,
    IReadOnlyList<PortInfo> Ports,
    IReadOnlyList<RadioInfo> Radios,
    TimeSpan? Uptime,
    decimal? CpuUtilization,
    decimal? MemoryUtilization,
    decimal? UplinkTransmitRate,
    decimal? UplinkReceiveRate,
    decimal? Temperature,
    string? AvailableFirmwareVersion);
