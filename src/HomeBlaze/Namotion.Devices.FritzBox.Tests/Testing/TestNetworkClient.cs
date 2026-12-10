using HomeBlaze.Abstractions.Networking;
using Namotion.Interceptor.Attributes;

namespace Namotion.Devices.FritzBox.Tests.Testing;

/// <summary>
/// A client entry of another router integration, which reports the MAC and IP address of a device it sees.
/// </summary>
[InterceptorSubject]
public partial class TestNetworkClient : INetworkClient
{
    public TestNetworkClient(string? macAddress = null, string? ipAddress = null)
    {
        MacAddress = macAddress;
        IpAddress = ipAddress;
    }

    public partial string? MacAddress { get; set; }

    public partial string? IpAddress { get; set; }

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
