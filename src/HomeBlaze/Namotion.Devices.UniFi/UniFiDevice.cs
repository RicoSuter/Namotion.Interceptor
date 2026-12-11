using System.ComponentModel;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.Abstractions.Devices;
using HomeBlaze.Abstractions.Networking;
using HomeBlaze.Abstractions.Sensors;
using Namotion.Devices.UniFi.Model;
using Namotion.Interceptor.Attributes;

namespace Namotion.Devices.UniFi;

/// <summary>
/// A UniFi device of the site, such as the gateway, a switch or an access point, keyed by its MAC address.
/// </summary>
[InterceptorSubject]
public partial class UniFiDevice : IDeviceInfo, ISoftwareState, INetworkAdapter, IConnectionState, IUptimeState, ITemperatureSensor, ITitleProvider, IIconProvider
{
    public UniFiDevice(string macAddress)
    {
        MacAddress = macAddress;
        Name = null;
        Model = null;
        Kind = UniFiDeviceKind.Unknown;
        State = null;
        IsConnected = false;
        SoftwareVersion = null;
        AvailableSoftwareUpdate = null;
        IsFirmwareUpdatable = null;
        Temperature = null;
        IpAddress = null;
        Uptime = null;
        CpuUtilization = null;
        MemoryUtilization = null;
        UplinkTransmitRate = null;
        UplinkReceiveRate = null;
        UplinkDeviceName = null;
        UplinkDeviceMacAddress = null;
        Ports = new Dictionary<int, UniFiPort>();
        Radios = new Dictionary<string, UniFiRadio>(StringComparer.Ordinal);
        Clients = new Dictionary<string, UniFiClient>(StringComparer.Ordinal);
        Devices = new Dictionary<string, UniFiDevice>(StringComparer.Ordinal);
    }

    [State(Position = 390)]
    public partial string? Name { get; internal set; }

    [Derived]
    public string? Manufacturer => "Ubiquiti";

    public partial string? Model { get; internal set; }

    public string? ProductCode => null;

    public string? SerialNumber => null;

    public string? HardwareRevision => null;

    [State(Position = 391)]
    public partial UniFiDeviceKind Kind { get; internal set; }

    /// <summary>
    /// The state the console reports, null when it reports none or one this version does not know.
    /// </summary>
    [State(Position = 392)]
    public partial UniFiDeviceState? State { get; internal set; }

    public partial bool IsConnected { get; internal set; }

    public partial string? SoftwareVersion { get; internal set; }

    /// <summary>
    /// The firmware version an update installs, from the internal API; null when no update is available or the
    /// internal API does not tell it.
    /// </summary>
    /// <remarks>
    /// Null also while the internal request fails, so null does not mean up to date then; <see cref="IsFirmwareUpdatable"/>
    /// comes from the official API.
    /// </remarks>
    public partial string? AvailableSoftwareUpdate { get; internal set; }

    [State(Position = 403)]
    [Category("Device")]
    public partial bool? IsFirmwareUpdatable { get; internal set; }

    /// <summary>
    /// The name of the device this device uses as its uplink, null for the gateway or when the uplink is not a device
    /// of the site.
    /// </summary>
    [State(Position = 404)]
    [Category("Network")]
    public partial string? UplinkDeviceName { get; internal set; }

    /// <summary>
    /// The MAC address of the device this device uses as its uplink, null for the gateway or when the uplink is not a
    /// device of the site.
    /// </summary>
    [State(Position = 405)]
    [Category("Network")]
    public partial string? UplinkDeviceMacAddress { get; internal set; }

    public partial string? IpAddress { get; internal set; }

    public partial string MacAddress { get; internal set; }

    public string? SubnetMask => null;

    public string? Gateway => null;

    public bool? IsWireless => null;

    public int? SignalStrength => null;

    public partial TimeSpan? Uptime { get; internal set; }

    /// <summary>
    /// The temperature of the device, from the internal API; null when the device has no sensor or the internal API
    /// does not tell it.
    /// </summary>
    public partial decimal? Temperature { get; internal set; }

    [State(Position = 410, Unit = StateUnit.Percent)]
    public partial decimal? CpuUtilization { get; internal set; }

    [State(Position = 411, Unit = StateUnit.Percent)]
    public partial decimal? MemoryUtilization { get; internal set; }

    /// <summary>
    /// The rate towards the uplink, in megabits per second.
    /// </summary>
    [State(Position = 412, Unit = StateUnit.MegabitPerSecond)]
    public partial decimal? UplinkTransmitRate { get; internal set; }

    /// <summary>
    /// The rate from the uplink, in megabits per second.
    /// </summary>
    [State(Position = 413, Unit = StateUnit.MegabitPerSecond)]
    public partial decimal? UplinkReceiveRate { get; internal set; }

    [State(Position = 420)]
    public partial Dictionary<int, UniFiPort> Ports { get; internal set; }

    [State(Position = 421)]
    public partial Dictionary<string, UniFiRadio> Radios { get; internal set; }

    /// <summary>
    /// The present clients connected to this device, the same subjects as in <see cref="UniFiConsole.Clients"/>.
    /// </summary>
    [State(Position = 422)]
    public partial Dictionary<string, UniFiClient> Clients { get; internal set; }

    /// <summary>
    /// The devices that use this device as their uplink, the same subjects as in <see cref="UniFiConsole.Devices"/>.
    /// A device whose uplinks lead back to itself, such as one that reports itself as its uplink, is not listed under
    /// any device of that loop, so the collection never forms a cycle.
    /// </summary>
    [State(Position = 423)]
    public partial Dictionary<string, UniFiDevice> Devices { get; internal set; }

    [Derived]
    [State(Position = 414)]
    public int ClientCount => Clients.Count;

    [Derived]
    public string? Title => Name ?? Model ?? MacAddress;

    [Derived]
    public string IconName => Kind switch
    {
        UniFiDeviceKind.Gateway => "Router",
        UniFiDeviceKind.Switch => "Hub",
        UniFiDeviceKind.AccessPoint => "WifiTethering",
        _ => "DeviceUnknown"
    };

    [Derived]
    public string? IconColor => IsConnected ? "Success" : null;

    /// <summary>
    /// The id of the device in the API, which clients and other devices use to name their uplink.
    /// </summary>
    internal string? ApiId { get; set; }

    /// <summary>
    /// The API id of the uplink device, null for the gateway.
    /// </summary>
    internal string? UplinkApiId { get; private set; }

    /// <summary>
    /// Writes the name and MAC address of the uplink device, null when there is none.
    /// </summary>
    internal void UpdateUplink(UniFiDevice? uplink)
    {
        UplinkDeviceName = uplink?.Title;
        UplinkDeviceMacAddress = uplink?.MacAddress;
    }

    /// <summary>
    /// Writes every value but the uplink device and the collections, which the console maintains.
    /// </summary>
    internal void Update(DeviceInfo info)
    {
        ApiId = info.Id;
        UplinkApiId = info.UplinkDeviceId;
        Name = info.Name;
        Model = info.Model;
        Kind = info.Kind ?? Kind;
        State = info.State;
        IsConnected = info.IsConnected;
        SoftwareVersion = info.FirmwareVersion;
        AvailableSoftwareUpdate = info.AvailableFirmwareVersion;
        IsFirmwareUpdatable = info.IsFirmwareUpdatable;
        Temperature = info.Temperature;
        IpAddress = info.IpAddress;
        Uptime = info.Uptime;
        CpuUtilization = info.CpuUtilization;
        MemoryUtilization = info.MemoryUtilization;
        UplinkTransmitRate = info.UplinkTransmitRate;
        UplinkReceiveRate = info.UplinkReceiveRate;
    }
}
