using HomeBlaze.Abstractions.Networking;
using HomeBlaze.Abstractions.Sensors;
using Namotion.Interceptor.Attributes;

namespace Namotion.Devices.Networking.Tests.Testing;

/// <summary>
/// A client entry of a router integration, which reports the MAC and IP address and the host name of a device it
/// sees, present unless set otherwise.
/// </summary>
[InterceptorSubject]
public partial class TestNetworkClient : INetworkClient, IPresenceSensor
{
    public TestNetworkClient(string? macAddress = null, string? ipAddress = null, string? hostName = null, bool isPresent = true)
    {
        MacAddress = macAddress;
        IpAddress = ipAddress;
        HostName = hostName;
        IsPresent = isPresent;
        DevicePath = null;
    }

    public partial string? MacAddress { get; set; }

    public partial string? IpAddress { get; set; }

    public partial string? HostName { get; set; }

    public partial bool? IsPresent { get; set; }

    public partial string? DevicePath { get; set; }

    public bool? IsWireless => null;
}

/// <summary>
/// A misdeclared subject that is both a client entry and a network adapter.
/// </summary>
[InterceptorSubject]
public partial class TestNetworkClientAndAdapter : INetworkClient, INetworkAdapter
{
    public TestNetworkClientAndAdapter(string? macAddress)
    {
        MacAddress = macAddress;
    }

    public partial string? MacAddress { get; set; }

    public string? IpAddress => null;

    public string? SubnetMask => null;

    public string? Gateway => null;

    public bool? IsWireless => null;

    public int? SignalStrength => null;
}
