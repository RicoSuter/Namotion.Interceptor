using Microsoft.Extensions.Time.Testing;
using Namotion.Devices.UniFi.Model;
using Namotion.Devices.UniFi.Tests.Testing;
using Xunit;

namespace Namotion.Devices.UniFi.Tests;

public class UniFiMergeTests
{
    private const string GatewayId = "gateway-id";
    private const string AccessPointId = "ap-id";
    private const string OtherAccessPointId = "ap2-id";
    private const string GatewayMac = "AA:00:00:00:00:01";
    private const string AccessPointMac = "AA:00:00:00:00:02";
    private const string OtherAccessPointMac = "AA:00:00:00:00:03";
    private const string ClientMac = "BB:00:00:00:00:01";

    private static readonly DateTimeOffset PollTime = new(2026, 5, 1, 12, 0, 0, TimeSpan.Zero);

    private static UniFiConsole CreateConsole(FakeTimeProvider? timeProvider = null) =>
        new() { TimeProvider = timeProvider ?? new FakeTimeProvider(PollTime) };

    private static List<DeviceInfo> DefaultDevices() =>
    [
        Snapshots.Device(GatewayId, GatewayMac, UniFiDeviceKind.Gateway),
        Snapshots.Device(AccessPointId, AccessPointMac, uplinkDeviceId: GatewayId),
        Snapshots.Device(OtherAccessPointId, OtherAccessPointMac, uplinkDeviceId: AccessPointId)
    ];

    [Fact]
    public void WhenASnapshotIsApplied_ThenDevicesAndClientsAreKeyedByUpperCaseMacAddress()
    {
        // Arrange
        var console = CreateConsole();
        var snapshot = Snapshots.Create(DefaultDevices(), [Snapshots.Client(ClientMac)]);

        // Act
        console.ApplySnapshot(snapshot);

        // Assert
        Assert.Equal([GatewayMac, AccessPointMac, OtherAccessPointMac], console.Devices.Keys.Order());
        Assert.Equal([ClientMac], console.Clients.Keys);
        Assert.Equal(ClientMac, console.Clients[ClientMac].MacAddress);
        Assert.Equal(GatewayMac, console.MacAddress);
        Assert.Equal("10.1.1", console.ApplicationVersion);
    }

    [Fact]
    public void WhenASecondSnapshotIsApplied_ThenTheSameSubjectInstancesAreUpdated()
    {
        // Arrange
        var console = CreateConsole();
        console.ApplySnapshot(Snapshots.Create(
            [Snapshots.Device(AccessPointId, AccessPointMac, ports: [new PortInfo(1, "UP", null, 1000, 2500, null, null)])],
            [Snapshots.Client(ClientMac, "10.0.0.5")],
            [Snapshots.Network("n1", "10.0.0.0/24")]));
        var device = console.Devices[AccessPointMac];
        var client = console.Clients[ClientMac];
        var network = console.Networks["n1"];
        var port = device.Ports[1];
        var devices = console.Devices;

        // Act
        console.ApplySnapshot(Snapshots.Create(
            [Snapshots.Device(AccessPointId, AccessPointMac, ports: [new PortInfo(1, "DOWN", null, null, 2500, null, null)])],
            [Snapshots.Client(ClientMac, "10.0.0.6")],
            [Snapshots.Network("n1", "10.0.0.0/24")]));

        // Assert
        Assert.Same(device, console.Devices[AccessPointMac]);
        Assert.Same(client, console.Clients[ClientMac]);
        Assert.Same(network, console.Networks["n1"]);
        Assert.Same(port, device.Ports[1]);
        Assert.Same(devices, console.Devices);
        Assert.Equal("DOWN", port.State);
        Assert.Equal("10.0.0.6", client.IpAddress);
    }

    [Fact]
    public void WhenADeviceUplinksToAnotherDevice_ThenItIsInThatDevicesConnectedDevices()
    {
        // Arrange
        var console = CreateConsole();

        // Act
        console.ApplySnapshot(Snapshots.Create(DefaultDevices()));

        // Assert
        Assert.Equal([AccessPointMac], console.Devices[GatewayMac].ConnectedDevices.Keys);
        Assert.Same(console.Devices[AccessPointMac], console.Devices[GatewayMac].ConnectedDevices[AccessPointMac]);
        Assert.Equal([OtherAccessPointMac], console.Devices[AccessPointMac].ConnectedDevices.Keys);
        Assert.Empty(console.Devices[OtherAccessPointMac].ConnectedDevices);
    }

    [Fact]
    public void WhenAClientIsListed_ThenItIsInItsUplinkDevicesAndItsNetworksClients()
    {
        // Arrange
        var console = CreateConsole();
        var snapshot = Snapshots.Create(
            DefaultDevices(),
            [Snapshots.Client(ClientMac, "10.0.40.130", uplinkDeviceId: AccessPointId)],
            [Snapshots.Network("n40", "10.0.40.0/24", 40)]);

        // Act
        console.ApplySnapshot(snapshot);

        // Assert
        var client = console.Clients[ClientMac];
        Assert.Same(client, console.Devices[AccessPointMac].Clients[ClientMac]);
        Assert.Same(client, console.Networks["n40"].Clients[ClientMac]);
        Assert.Equal("Device " + AccessPointId, client.UplinkDeviceName);
        Assert.Equal(AccessPointMac, client.UplinkDeviceMacAddress);
        Assert.Equal(1, console.Networks["n40"].ClientCount);
    }

    [Fact]
    public void WhenAClientMovesToAnotherAccessPoint_ThenOnlyTheSharedCollectionsChange()
    {
        // Arrange
        var console = CreateConsole();
        console.ApplySnapshot(Snapshots.Create(DefaultDevices(), [Snapshots.Client(ClientMac, uplinkDeviceId: AccessPointId)]));
        var client = console.Clients[ClientMac];

        // Act
        console.ApplySnapshot(Snapshots.Create(DefaultDevices(), [Snapshots.Client(ClientMac, uplinkDeviceId: OtherAccessPointId)]));

        // Assert
        Assert.Same(client, console.Clients[ClientMac]);
        Assert.Empty(console.Devices[AccessPointMac].Clients);
        Assert.Same(client, console.Devices[OtherAccessPointMac].Clients[ClientMac]);
        Assert.Equal(OtherAccessPointMac, client.UplinkDeviceMacAddress);
    }

    [Fact]
    public void WhenAClientsIpIsInOneSubnet_ThenItGetsThatNetworksVlan()
    {
        // Arrange
        var console = CreateConsole();
        var snapshot = Snapshots.Create(
            clients: [Snapshots.Client(ClientMac, "10.0.40.130")],
            networks: [Snapshots.Network("n1", "10.0.1.0/24", 1), Snapshots.Network("n40", "10.0.40.0/24", 40)]);

        // Act
        console.ApplySnapshot(snapshot);

        // Assert
        var client = console.Clients[ClientMac];
        Assert.Equal(40, client.VlanId);
        Assert.Equal("Network n40", client.NetworkName);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("192.168.9.9")]
    [InlineData("10.0.40.130")]
    public void WhenAClientsIpIsInNoSubnetOrTwoSubnets_ThenItHasNoVlan(string? ipAddress)
    {
        // Arrange
        var console = CreateConsole();
        var snapshot = Snapshots.Create(
            clients: [Snapshots.Client(ClientMac, ipAddress)],
            networks: [Snapshots.Network("n1", "10.0.0.0/16", 1), Snapshots.Network("n40", "10.0.40.0/24", 40)]);

        // Act
        console.ApplySnapshot(snapshot);

        // Assert
        var client = console.Clients[ClientMac];
        Assert.Null(client.VlanId);
        Assert.Null(client.NetworkName);
    }

    [Fact]
    public void WhenAWirelessClientsNetworkHasOneEnabledWifi_ThenItGetsThatWifiName()
    {
        // Arrange
        var console = CreateConsole();
        var snapshot = Snapshots.Create(
            clients: [Snapshots.Client(ClientMac, "10.0.40.130"), Snapshots.Client("BB:00:00:00:00:02", "10.0.40.131", "WIRED")],
            networks: [Snapshots.Network("n40", "10.0.40.0/24", 40)],
            wifiNetworks: [Snapshots.Wifi("w1", "n40"), Snapshots.Wifi("w2", "n40", isEnabled: false)]);

        // Act
        console.ApplySnapshot(snapshot);

        // Assert
        Assert.Equal("Wifi w1", console.Clients[ClientMac].WifiNetworkName);
        Assert.Null(console.Clients["BB:00:00:00:00:02"].WifiNetworkName);
        Assert.Equal("Wifi w1", console.Networks["n40"].WifiNetworkNames);
    }

    [Fact]
    public void WhenTheNetworkHasTwoEnabledWifis_ThenTheWifiNameIsNull()
    {
        // Arrange
        var console = CreateConsole();
        var snapshot = Snapshots.Create(
            clients: [Snapshots.Client(ClientMac, "10.0.40.130")],
            networks: [Snapshots.Network("n40", "10.0.40.0/24", 40)],
            wifiNetworks: [Snapshots.Wifi("w1", "n40"), Snapshots.Wifi("w2", "n40")]);

        // Act
        console.ApplySnapshot(snapshot);

        // Assert
        Assert.Null(console.Clients[ClientMac].WifiNetworkName);
    }

    [Fact]
    public void WhenAWifiServesTheNetworkThroughAPresharedKey_ThenItCountsForThatNetwork()
    {
        // Arrange
        var console = CreateConsole();
        var snapshot = Snapshots.Create(
            clients: [Snapshots.Client(ClientMac, "10.0.40.130")],
            networks: [Snapshots.Network("n1", "10.0.1.0/24", 1), Snapshots.Network("n40", "10.0.40.0/24", 40)],
            wifiNetworks: [Snapshots.Wifi("w1", "n40"), Snapshots.Wifi("w2", "n1", presharedKeyNetworkIds: ["n40"])]);

        // Act
        console.ApplySnapshot(snapshot);

        // Assert
        Assert.Null(console.Clients[ClientMac].WifiNetworkName);
        Assert.Equal(2, console.Networks["n40"].WifiNetworks.Count);
        Assert.Single(console.Networks["n1"].WifiNetworks);
    }

    [Fact]
    public void WhenAClientIsNoLongerListed_ThenItStaysWithIsPresentFalseAndLeavesTheSharedCollections()
    {
        // Arrange
        var console = CreateConsole();
        var networks = new[] { Snapshots.Network("n40", "10.0.40.0/24", 40) };
        console.ApplySnapshot(Snapshots.Create(DefaultDevices(), [Snapshots.Client(ClientMac, "10.0.40.130", uplinkDeviceId: AccessPointId)], networks));
        var client = console.Clients[ClientMac];

        // Act
        console.ApplySnapshot(Snapshots.Create(DefaultDevices(), [], networks));

        // Assert
        Assert.Same(client, console.Clients[ClientMac]);
        Assert.False(client.IsPresent);
        Assert.Empty(console.Devices[AccessPointMac].Clients);
        Assert.Empty(console.Networks["n40"].Clients);
        Assert.Equal(1, console.ClientCount);
        Assert.Equal(0, console.PresentClientCount);
        Assert.Equal("10.0.40.130", client.IpAddress);
    }

    [Fact]
    public void WhenAClientIsListed_ThenItIsPresentAndLastSeenIsThePollTime()
    {
        // Arrange
        var timeProvider = new FakeTimeProvider(PollTime);
        var console = CreateConsole(timeProvider);
        console.ApplySnapshot(Snapshots.Create(clients: [Snapshots.Client(ClientMac)]));
        timeProvider.Advance(TimeSpan.FromMinutes(1));

        // Act
        console.ApplySnapshot(Snapshots.Create(clients: [Snapshots.Client(ClientMac)]));

        // Assert
        var client = console.Clients[ClientMac];
        Assert.True(client.IsPresent);
        Assert.Equal(PollTime.AddMinutes(1), client.LastSeen);
        Assert.Equal(PollTime.AddMinutes(1), console.LastUpdated);
    }

    [Fact]
    public void WhenADeviceIsNoLongerListed_ThenItIsRemovedFromEveryCollection()
    {
        // Arrange
        var console = CreateConsole();
        console.ApplySnapshot(Snapshots.Create(DefaultDevices(), [Snapshots.Client(ClientMac, uplinkDeviceId: AccessPointId)]));
        var gateway = console.Devices[GatewayMac];

        // Act
        console.ApplySnapshot(Snapshots.Create(
            [Snapshots.Device(GatewayId, GatewayMac, UniFiDeviceKind.Gateway), Snapshots.Device(OtherAccessPointId, OtherAccessPointMac, uplinkDeviceId: AccessPointId)],
            [Snapshots.Client(ClientMac, uplinkDeviceId: AccessPointId)]));

        // Assert
        Assert.DoesNotContain(AccessPointMac, console.Devices.Keys);
        Assert.Empty(gateway.ConnectedDevices);
        Assert.Null(console.Clients[ClientMac].UplinkDeviceMacAddress);
        Assert.Equal(2, console.DeviceCount);
    }
}
