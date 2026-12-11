using System.Reactive.Concurrency;
using System.Reactive.Linq;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Namotion.Devices.UniFi.Model;
using Namotion.Devices.UniFi.Tests.Testing;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking;
using Xunit;

namespace Namotion.Devices.UniFi.Tests.Merge;

public class UniFiMergeTests
{
    private const string GatewayId = "gateway-id";
    private const string AccessPointId = "ap-id";
    private const string OtherAccessPointId = "ap2-id";
    private const string GatewayMac = "AA:00:00:00:00:01";
    private const string AccessPointMac = "AA:00:00:00:00:02";
    private const string OtherAccessPointMac = "AA:00:00:00:00:03";
    private const string ClientMac = "BB:00:00:00:00:01";
    private const string LeafMac = "CC:00:00:00:00:FF";

    private static readonly DateTimeOffset PollTime = new(2026, 5, 1, 12, 0, 0, TimeSpan.Zero);

    private static UniFiConsole CreateConsole(FakeTimeProvider? timeProvider = null) =>
        new(NullLogger<UniFiConsole>.Instance) { TimeProvider = timeProvider ?? new FakeTimeProvider(PollTime) };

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
        console.SnapshotMerger.Apply(snapshot);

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
        console.SnapshotMerger.Apply(Snapshots.Create(
            [Snapshots.Device(AccessPointId, AccessPointMac, ports: [Snapshots.Port(1, UniFiPortState.Up)])],
            [Snapshots.Client(ClientMac, "10.0.0.5")],
            [Snapshots.Network("n1", "10.0.0.0/24")]));
        var device = console.Devices[AccessPointMac];
        var client = console.Clients[ClientMac];
        var network = console.Networks["n1"];
        var port = device.Ports[1];
        var devices = console.Devices;

        // Act
        console.SnapshotMerger.Apply(Snapshots.Create(
            [Snapshots.Device(AccessPointId, AccessPointMac, ports: [Snapshots.Port(1, UniFiPortState.Down, speed: null)])],
            [Snapshots.Client(ClientMac, "10.0.0.6")],
            [Snapshots.Network("n1", "10.0.0.0/24")]));

        // Assert
        Assert.Same(device, console.Devices[AccessPointMac]);
        Assert.Same(client, console.Clients[ClientMac]);
        Assert.Same(network, console.Networks["n1"]);
        Assert.Same(port, device.Ports[1]);
        Assert.Same(devices, console.Devices);
        Assert.Equal(UniFiPortState.Down, port.State);
        Assert.Equal("10.0.0.6", client.IpAddress);
    }

    [Fact]
    public void WhenADeviceUplinksToAnotherDevice_ThenItIsInThatDevicesDevices()
    {
        // Arrange
        var console = CreateConsole();

        // Act
        console.SnapshotMerger.Apply(Snapshots.Create(DefaultDevices()));

        // Assert
        Assert.Equal([AccessPointMac], console.Devices[GatewayMac].Devices.Keys);
        Assert.Same(console.Devices[AccessPointMac], console.Devices[GatewayMac].Devices[AccessPointMac]);
        Assert.Equal([OtherAccessPointMac], console.Devices[AccessPointMac].Devices.Keys);
        Assert.Empty(console.Devices[OtherAccessPointMac].Devices);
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
        console.SnapshotMerger.Apply(snapshot);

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
        console.SnapshotMerger.Apply(Snapshots.Create(DefaultDevices(), [Snapshots.Client(ClientMac, uplinkDeviceId: AccessPointId)]));
        var client = console.Clients[ClientMac];
        var clients = console.Clients;
        var publishedClients = console.Devices[AccessPointMac].Clients;

        // Act
        console.SnapshotMerger.Apply(Snapshots.Create(DefaultDevices(), [Snapshots.Client(ClientMac, uplinkDeviceId: OtherAccessPointId)]));

        // Assert
        Assert.Same(clients, console.Clients);
        Assert.Same(client, console.Clients[ClientMac]);
        Assert.Empty(console.Devices[AccessPointMac].Clients);
        Assert.Same(client, console.Devices[OtherAccessPointMac].Clients[ClientMac]);
        Assert.Equal(OtherAccessPointMac, client.UplinkDeviceMacAddress);
        Assert.Same(client, publishedClients[ClientMac]);
    }

    [Fact]
    public void WhenAnUnchangedSnapshotIsAppliedAgain_ThenTheSharedDictionariesKeepTheirInstances()
    {
        // Arrange
        var console = CreateConsole();
        var snapshot = Snapshots.Create(
            DefaultDevices(),
            [Snapshots.Client(ClientMac, "10.0.40.130", uplinkDeviceId: AccessPointId)],
            [Snapshots.Network("n40", "10.0.40.0/24", 40)],
            [Snapshots.Wifi("w1", "n40")]);
        console.SnapshotMerger.Apply(snapshot);
        var deviceClients = console.Devices[AccessPointMac].Clients;
        var connectedDevices = console.Devices[GatewayMac].Devices;
        var networkClients = console.Networks["n40"].Clients;
        var networkWifiNetworks = console.Networks["n40"].WifiNetworks;

        // Act
        console.SnapshotMerger.Apply(snapshot);

        // Assert
        Assert.Same(deviceClients, console.Devices[AccessPointMac].Clients);
        Assert.Same(connectedDevices, console.Devices[GatewayMac].Devices);
        Assert.Same(networkClients, console.Networks["n40"].Clients);
        Assert.Same(networkWifiNetworks, console.Networks["n40"].WifiNetworks);
    }

    [Fact]
    public void WhenTwoRadiosShareABand_ThenBothAreKeptByTheirKeys()
    {
        // Arrange
        var console = CreateConsole();
        RadioInfo[] radios = [new("5GHz", "5GHz", 36, 80, null, null), new("5GHz 2", "5GHz", 100, 80, null, null)];

        // Act
        console.SnapshotMerger.Apply(Snapshots.Create([Snapshots.Device(AccessPointId, AccessPointMac, radios: radios)]));

        // Assert
        var deviceRadios = console.Devices[AccessPointMac].Radios;
        Assert.Equal(["5GHz", "5GHz 2"], deviceRadios.Keys.Order());
        Assert.Equal(100, deviceRadios["5GHz 2"].Channel);
        Assert.Equal("5GHz", deviceRadios["5GHz 2"].Band);
    }

    [Fact]
    public void WhenAClientMacAddressIsListedTwice_ThenApplyingThrowsAndChangesNothing()
    {
        // Arrange
        var console = CreateConsole();
        var snapshot = Snapshots.Create(DefaultDevices(), [Snapshots.Client(ClientMac), Snapshots.Client(ClientMac)]);

        // Act & Assert
        var exception = Assert.Throws<InvalidOperationException>(() => console.SnapshotMerger.Apply(snapshot));
        Assert.Contains(ClientMac, exception.Message);
        Assert.Contains("clients", exception.Message);
        Assert.Empty(console.Devices);
    }

    [Fact]
    public void WhenADeviceMacAddressIsListedTwice_ThenApplyingThrows()
    {
        // Arrange
        var console = CreateConsole();
        var snapshot = Snapshots.Create([Snapshots.Device(GatewayId, GatewayMac), Snapshots.Device(AccessPointId, GatewayMac)]);

        // Act & Assert
        var exception = Assert.Throws<InvalidOperationException>(() => console.SnapshotMerger.Apply(snapshot));
        Assert.Contains(GatewayMac, exception.Message);
        Assert.Contains("devices", exception.Message);
    }

    [Fact]
    public void WhenTwoDevicesAreGateways_ThenTheConsoleHasNoGatewayMacAddress()
    {
        // Arrange
        var console = CreateConsole();

        // Act
        console.SnapshotMerger.Apply(Snapshots.Create([
            Snapshots.Device(GatewayId, GatewayMac, UniFiDeviceKind.Gateway),
            Snapshots.Device(AccessPointId, AccessPointMac, UniFiDeviceKind.Gateway)]));

        // Assert
        Assert.Null(console.MacAddress);
    }

    [Fact]
    public void WhenAWifiListsANetworkTwice_ThenTheNetworkHoldsItOnce()
    {
        // Arrange
        var console = CreateConsole();
        var snapshot = Snapshots.Create(
            networks: [Snapshots.Network("n40", "10.0.40.0/24", 40)],
            wifiNetworks: [Snapshots.Wifi("w1", "n40", presharedKeyNetworkIds: ["n40", "n40"])]);

        // Act
        console.SnapshotMerger.Apply(snapshot);

        // Assert
        Assert.Single(console.Networks["n40"].WifiNetworks);
    }

    [Fact]
    public void WhenAWifiServesANetwork_ThenTheNetworkReferencesTheConsolesWifiSubject()
    {
        // Arrange
        var console = CreateConsole();
        var snapshot = Snapshots.Create(
            networks: [Snapshots.Network("n40", "10.0.40.0/24", 40)],
            wifiNetworks: [Snapshots.Wifi("w1", "n40")]);

        // Act
        console.SnapshotMerger.Apply(snapshot);

        // Assert
        Assert.Same(console.WifiNetworks["w1"], console.Networks["n40"].WifiNetworks["w1"]);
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
        console.SnapshotMerger.Apply(snapshot);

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
        console.SnapshotMerger.Apply(snapshot);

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
            clients: [Snapshots.Client(ClientMac, "10.0.40.130"), Snapshots.Client("BB:00:00:00:00:02", "10.0.40.131", UniFiClientConnectionType.Wired)],
            networks: [Snapshots.Network("n40", "10.0.40.0/24", 40)],
            wifiNetworks: [Snapshots.Wifi("w1", "n40"), Snapshots.Wifi("w2", "n40", isEnabled: false)]);

        // Act
        console.SnapshotMerger.Apply(snapshot);

        // Assert
        Assert.Equal("Wifi w1", console.Clients[ClientMac].WifiNetworkName);
        Assert.Null(console.Clients["BB:00:00:00:00:02"].WifiNetworkName);
        Assert.Equal("Wifi w1", console.Networks["n40"].WifiNetworkNames);
    }

    [Fact]
    public void WhenTheClientReportsItsWifi_ThenItWinsOverTheInferredOne()
    {
        // Arrange
        var console = CreateConsole();
        var snapshot = Snapshots.Create(
            clients: [Snapshots.Client(ClientMac, "10.0.40.130", wifiNetworkName: "Wifi reported"), Snapshots.Client("BB:00:00:00:00:02", "10.0.40.131")],
            networks: [Snapshots.Network("n40", "10.0.40.0/24", 40)],
            wifiNetworks: [Snapshots.Wifi("w1", "n40")]);

        // Act
        console.SnapshotMerger.Apply(snapshot);

        // Assert
        Assert.Equal("Wifi reported", console.Clients[ClientMac].WifiNetworkName);
        Assert.Equal("Wifi w1", console.Clients["BB:00:00:00:00:02"].WifiNetworkName);
    }

    [Fact]
    public void WhenAWiredClientReportsAWifiAndSignal_ThenBothAreNull()
    {
        // Arrange
        var console = CreateConsole();
        var snapshot = Snapshots.Create(clients: [Snapshots.Client(ClientMac, type: UniFiClientConnectionType.Wired, wifiNetworkName: "Wifi reported", signalStrength: -50)]);

        // Act
        console.SnapshotMerger.Apply(snapshot);

        // Assert
        Assert.Null(console.Clients[ClientMac].WifiNetworkName);
        Assert.Null(console.Clients[ClientMac].SignalStrength);
    }

    [Fact]
    public void WhenAWirelessClientLeaves_ThenItsSignalStrengthIsCleared()
    {
        // Arrange
        var console = CreateConsole();
        console.SnapshotMerger.Apply(Snapshots.Create(clients: [Snapshots.Client(ClientMac, signalStrength: -61)]));
        var signalWhilePresent = console.Clients[ClientMac].SignalStrength;

        // Act
        console.SnapshotMerger.Apply(Snapshots.Create());

        // Assert
        Assert.Equal(-61, signalWhilePresent);
        Assert.False(console.Clients[ClientMac].IsPresent);
        Assert.Null(console.Clients[ClientMac].SignalStrength);
    }

    [Fact]
    public void WhenADeviceAndPortCarryInternalValues_ThenTheSubjectsTakeThemAndClearThemWhenTheyAreGone()
    {
        // Arrange
        var console = CreateConsole();
        var device = Snapshots.Device(AccessPointId, AccessPointMac, ports: [Snapshots.Port(1, poePower: 4.5m)]) with
        {
            Temperature = 48m,
            AvailableFirmwareVersion = "8.9.0"
        };
        console.SnapshotMerger.Apply(Snapshots.Create([device]));
        var subject = console.Devices[AccessPointMac];
        var valuesBefore = (subject.Temperature, subject.AvailableSoftwareUpdate, subject.Ports[1].PoEPower);

        // Act
        console.SnapshotMerger.Apply(Snapshots.Create([Snapshots.Device(AccessPointId, AccessPointMac, ports: [Snapshots.Port(1)])]));

        // Assert
        Assert.Equal((48m, "8.9.0", 4.5m), valuesBefore);
        Assert.Null(subject.Temperature);
        Assert.Null(subject.AvailableSoftwareUpdate);
        Assert.Null(subject.Ports[1].PoEPower);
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
        console.SnapshotMerger.Apply(snapshot);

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
        console.SnapshotMerger.Apply(snapshot);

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
        console.SnapshotMerger.Apply(Snapshots.Create(DefaultDevices(), [Snapshots.Client(ClientMac, "10.0.40.130", uplinkDeviceId: AccessPointId)], networks));
        var client = console.Clients[ClientMac];

        // Act
        console.SnapshotMerger.Apply(Snapshots.Create(DefaultDevices(), [], networks));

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
        console.SnapshotMerger.Apply(Snapshots.Create(clients: [Snapshots.Client(ClientMac)]));
        timeProvider.Advance(TimeSpan.FromMinutes(1));

        // Act
        console.SnapshotMerger.Apply(Snapshots.Create(clients: [Snapshots.Client(ClientMac)]));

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
        console.SnapshotMerger.Apply(Snapshots.Create(DefaultDevices(), [Snapshots.Client(ClientMac, uplinkDeviceId: AccessPointId)]));
        var gateway = console.Devices[GatewayMac];

        // Act
        console.SnapshotMerger.Apply(Snapshots.Create(
            [Snapshots.Device(GatewayId, GatewayMac, UniFiDeviceKind.Gateway), Snapshots.Device(OtherAccessPointId, OtherAccessPointMac, uplinkDeviceId: AccessPointId)],
            [Snapshots.Client(ClientMac, uplinkDeviceId: AccessPointId)]));

        // Assert
        Assert.DoesNotContain(AccessPointMac, console.Devices.Keys);
        Assert.Empty(gateway.Devices);
        Assert.Null(console.Clients[ClientMac].UplinkDeviceMacAddress);
        Assert.Equal(2, console.DeviceCount);
    }

    [Fact]
    public void WhenADeviceUplinksToAnotherDevice_ThenItCarriesTheUplinkNameAndMacAddress()
    {
        // Arrange
        var console = CreateConsole();
        var devices = DefaultDevices();
        devices.Add(Snapshots.Device("orphan-id", "AA:00:00:00:00:09", uplinkDeviceId: "unknown-id"));

        // Act
        console.SnapshotMerger.Apply(Snapshots.Create(devices));

        // Assert
        Assert.Equal("Device " + GatewayId, console.Devices[AccessPointMac].UplinkDeviceName);
        Assert.Equal(GatewayMac, console.Devices[AccessPointMac].UplinkDeviceMacAddress);
        Assert.Equal("Device " + AccessPointId, console.Devices[OtherAccessPointMac].UplinkDeviceName);
        Assert.Equal(AccessPointMac, console.Devices[OtherAccessPointMac].UplinkDeviceMacAddress);
        Assert.Null(console.Devices[GatewayMac].UplinkDeviceName);
        Assert.Null(console.Devices[GatewayMac].UplinkDeviceMacAddress);
        Assert.Null(console.Devices["AA:00:00:00:00:09"].UplinkDeviceName);
        Assert.Null(console.Devices["AA:00:00:00:00:09"].UplinkDeviceMacAddress);
    }

    [Fact]
    public void WhenTheUplinkDeviceLeaves_ThenTheUplinkNameAndMacAddressAreCleared()
    {
        // Arrange
        var console = CreateConsole();
        console.SnapshotMerger.Apply(Snapshots.Create(DefaultDevices()));
        var otherAccessPoint = console.Devices[OtherAccessPointMac];

        // Act
        console.SnapshotMerger.Apply(Snapshots.Create(
            [Snapshots.Device(GatewayId, GatewayMac, UniFiDeviceKind.Gateway), Snapshots.Device(OtherAccessPointId, OtherAccessPointMac, uplinkDeviceId: AccessPointId)]));

        // Assert
        Assert.Null(otherAccessPoint.UplinkDeviceName);
        Assert.Null(otherAccessPoint.UplinkDeviceMacAddress);
    }

    [Fact]
    public void WhenAPollCannotTellTheKindOfADevice_ThenItKeepsItsKindAndTheConsoleKeepsTheGatewayMacAddress()
    {
        // Arrange
        var console = CreateConsole();
        console.SnapshotMerger.Apply(Snapshots.Create(DefaultDevices()));

        // Act
        console.SnapshotMerger.Apply(Snapshots.Create([
            Snapshots.Device(GatewayId, GatewayMac, kind: null),
            Snapshots.Device(AccessPointId, AccessPointMac, uplinkDeviceId: GatewayId),
            Snapshots.Device(OtherAccessPointId, OtherAccessPointMac, uplinkDeviceId: AccessPointId)]));

        // Assert
        Assert.Equal(UniFiDeviceKind.Gateway, console.Devices[GatewayMac].Kind);
        Assert.Equal(GatewayMac, console.MacAddress);
    }

    [Fact]
    public void WhenTheKindOfANewDeviceIsUnknown_ThenItsKindIsUnknown()
    {
        // Arrange
        var console = CreateConsole();

        // Act
        console.SnapshotMerger.Apply(Snapshots.Create([Snapshots.Device(GatewayId, GatewayMac, kind: null)]));

        // Assert
        Assert.Equal(UniFiDeviceKind.Unknown, console.Devices[GatewayMac].Kind);
        Assert.Null(console.MacAddress);
    }

    [Theory]
    [InlineData(UniFiClientConnectionType.Wireless, true)]
    [InlineData(UniFiClientConnectionType.Wired, false)]
    [InlineData(UniFiClientConnectionType.Vpn, null)]
    [InlineData(UniFiClientConnectionType.Teleport, null)]
    [InlineData(null, null)]
    public void WhenAClientHasAConnectionType_ThenIsWirelessIsOnlySetForWiredAndWireless(UniFiClientConnectionType? type, bool? expectedIsWireless)
    {
        // Arrange
        var console = CreateConsole();

        // Act
        console.SnapshotMerger.Apply(Snapshots.Create(clients: [Snapshots.Client(ClientMac, type: type)]));

        // Assert
        Assert.Equal(expectedIsWireless, console.Clients[ClientMac].IsWireless);
        Assert.Equal(type, console.Clients[ClientMac].ConnectionType);
    }

    [Fact]
    public void WhenADeviceListsAPortTwice_ThenApplyingThrowsWithTheDeviceInTheMessage()
    {
        // Arrange
        var console = CreateConsole();
        PortInfo[] ports = [Snapshots.Port(1, UniFiPortState.Up), Snapshots.Port(1, UniFiPortState.Down)];
        var snapshot = Snapshots.Create([Snapshots.Device(AccessPointId, AccessPointMac, ports: ports)]);

        // Act & Assert
        var exception = Assert.Throws<InvalidOperationException>(() => console.SnapshotMerger.Apply(snapshot));
        Assert.Equal($"The snapshot lists the key '1' more than once in the ports of device {AccessPointMac}.", exception.Message);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void WhenDeviceUplinksFormACycle_ThenNoDeviceIsListedBelowItself(int cycleLength)
    {
        // Arrange
        var console = CreateConsole();
        var snapshot = Snapshots.Create(CreateUplinkCycle(cycleLength));

        // Act
        console.SnapshotMerger.Apply(snapshot);

        // Assert
        Assert.All(console.Devices.Values, device => Assert.False(IsBelowItself(device)));
        Assert.Equal([LeafMac], console.Devices[CycleMac(0)].Devices.Keys);
        for (var index = 0; index < cycleLength; index++)
        {
            Assert.Equal(CycleMac((index + 1) % cycleLength), console.Devices[CycleMac(index)].UplinkDeviceMacAddress);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void WhenDevicesInAnUplinkCycleAreNoLongerListed_ThenTheyAreDetached(int cycleLength)
    {
        // Arrange
        var console = CreateConsole();
        ((IInterceptorSubject)console).Context.AddFallbackContext(InterceptorSubjectContext
            .Create()
            .WithFullPropertyTracking()
            .WithRegistry());
        console.SnapshotMerger.Apply(Snapshots.Create(CreateUplinkCycle(cycleLength)));
        var devices = console.Devices.Values.ToArray();
        Assert.All(devices, device => Assert.NotNull(device.TryGetRegisteredSubject()));

        // Act
        console.SnapshotMerger.Apply(Snapshots.Create());

        // Assert
        Assert.Empty(console.Devices);
        Assert.All(devices, device => Assert.Null(device.TryGetRegisteredSubject()));
    }

    [Fact]
    public void WhenTwoDevicesSwapTheirUplink_ThenNoWriteListsADeviceBelowItself()
    {
        // Arrange
        var console = CreateConsole();
        var context = InterceptorSubjectContext
            .Create()
            .WithFullPropertyTracking()
            .WithRegistry();
        ((IInterceptorSubject)console).Context.AddFallbackContext(context);
        console.SnapshotMerger.Apply(Snapshots.Create([
            Snapshots.Device(AccessPointId, AccessPointMac, uplinkDeviceId: OtherAccessPointId),
            Snapshots.Device(OtherAccessPointId, OtherAccessPointMac)]));
        Assert.Equal([AccessPointMac], console.Devices[OtherAccessPointMac].Devices.Keys);

        var isCycleSeen = false;
        using var subscription = context.GetPropertyChangeObservable(ImmediateScheduler.Instance)
            .Where(change => change.Property.Subject is UniFiDevice && change.Property.Name == nameof(UniFiDevice.Devices))
            .Subscribe(_ => isCycleSeen |= console.Devices.Values.Any(IsBelowItself));

        // Act
        console.SnapshotMerger.Apply(Snapshots.Create([
            Snapshots.Device(AccessPointId, AccessPointMac),
            Snapshots.Device(OtherAccessPointId, OtherAccessPointMac, uplinkDeviceId: AccessPointId)]));

        // Assert
        Assert.False(isCycleSeen);
        Assert.Equal([OtherAccessPointMac], console.Devices[AccessPointMac].Devices.Keys);
        Assert.Empty(console.Devices[OtherAccessPointMac].Devices);
    }

    private static string CycleMac(int index) => $"CC:00:00:00:00:{index:X2}";

    /// <returns>Devices whose uplinks form a cycle of the given length, and a device whose uplink is the first of them.</returns>
    private static List<DeviceInfo> CreateUplinkCycle(int cycleLength)
    {
        var devices = new List<DeviceInfo>();
        for (var index = 0; index < cycleLength; index++)
        {
            devices.Add(Snapshots.Device($"cycle-{index}", CycleMac(index), uplinkDeviceId: $"cycle-{(index + 1) % cycleLength}"));
        }

        devices.Add(Snapshots.Device("leaf", LeafMac, uplinkDeviceId: "cycle-0"));
        return devices;
    }

    private static bool IsBelowItself(UniFiDevice device)
    {
        var pending = new Stack<UniFiDevice>(device.Devices.Values);
        var visited = new HashSet<UniFiDevice>(ReferenceEqualityComparer.Instance);
        while (pending.TryPop(out var current))
        {
            if (ReferenceEquals(current, device))
            {
                return true;
            }

            if (visited.Add(current))
            {
                foreach (var child in current.Devices.Values)
                {
                    pending.Push(child);
                }
            }
        }

        return false;
    }
}
