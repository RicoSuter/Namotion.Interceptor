using System.Net;
using System.Text.Json.Nodes;
using Namotion.Devices.UniFi.Client;
using Namotion.Devices.UniFi.Client.Errors;
using Namotion.Devices.UniFi.Tests.Testing;
using Xunit;

namespace Namotion.Devices.UniFi.Tests.Client;

public class UniFiPollerTests
{
    private static readonly Guid SiteId = Fixtures.GetId("siteId");

    [Fact]
    public async Task WhenTheSiteIsPolled_ThenEveryDeviceHasItsKind()
    {
        // Arrange
        var handler = Fixtures.CreateHandler();

        // Act
        var snapshot = await Fixtures.PollAsync(handler);

        // Assert
        var kinds = snapshot.Devices.ToDictionary(device => device.Id, device => device.Kind);
        Assert.Equal(5, kinds.Count);
        Assert.Equal(UniFiDeviceKind.Gateway, kinds[Fixtures.GetId("gateway").ToString()]);
        Assert.Equal(UniFiDeviceKind.AccessPoint, kinds[Fixtures.GetId("accessPoint").ToString()]);
        Assert.Equal(UniFiDeviceKind.Switch, kinds[Fixtures.GetId("switch").ToString()]);
        Assert.Equal(1, kinds.Values.Count(kind => kind == UniFiDeviceKind.Gateway));
        Assert.Equal(3, kinds.Values.Count(kind => kind == UniFiDeviceKind.Switch));
    }

    [Fact]
    public async Task WhenTheSiteIsPolled_ThenDeviceStatisticsAndPortsAreMapped()
    {
        // Arrange
        var switchId = Fixtures.GetId("switch");
        var statistics = JsonNode.Parse(Fixtures.Read($"device-statistics-{switchId}.json"))!;
        var detail = JsonNode.Parse(Fixtures.Read($"device-{switchId}.json"))!;
        var firstPort = detail["interfaces"]!["ports"]!.AsArray()[0]!;

        // Act
        var snapshot = await Fixtures.PollAsync(Fixtures.CreateHandler());

        // Assert
        var device = snapshot.Devices.Single(candidate => candidate.Id == switchId.ToString());
        Assert.Equal(TimeSpan.FromSeconds(statistics["uptimeSec"]!.GetValue<long>()), device.Uptime);
        Assert.Equal(statistics["cpuUtilizationPct"]!.GetValue<decimal>() / 100m, device.CpuUtilization);
        Assert.Equal(statistics["memoryUtilizationPct"]!.GetValue<decimal>() / 100m, device.MemoryUtilization);
        Assert.Equal(statistics["uplink"]!["txRateBps"]!.GetValue<long>() / 1_000_000m, device.UplinkTransmitRate);
        Assert.Equal(statistics["uplink"]!["rxRateBps"]!.GetValue<long>() / 1_000_000m, device.UplinkReceiveRate);
        Assert.True(device.IsConnected);
        Assert.Equal("00:00:5E:00:53:33", device.MacAddress);

        var port = device.Ports.Single(candidate => candidate.Index == 1);
        Assert.Equal(firstPort["speedMbps"]!.GetValue<int>(), port.Speed);
        Assert.Equal(firstPort["maxSpeedMbps"]!.GetValue<int>(), port.MaximumSpeed);
        Assert.Equal(UniFiPoEState.Up, port.PoEState);
        Assert.Equal(firstPort["poe"]!["standard"]!.GetValue<string>(), port.PoEStandard);
        Assert.Equal(UniFiPortConnector.Rj45, port.Connector);
        Assert.Equal(UniFiPortState.Up, port.State);
    }

    [Fact]
    public async Task WhenAnAccessPointIsPolled_ThenRadiosCarryBandAndRetries()
    {
        // Arrange & Act
        var snapshot = await Fixtures.PollAsync(Fixtures.CreateHandler());

        // Assert
        var device = snapshot.Devices.Single(candidate => candidate.Id == Fixtures.GetId("accessPoint").ToString());
        Assert.Equal(["2.4GHz", "5GHz", "6GHz"], device.Radios.Select(radio => radio.Band));
        Assert.Equal(0.25m, device.Radios[0].TransmitRetries);
        Assert.Equal(6, device.Radios[0].Channel);
        Assert.Equal(160, device.Radios[2].ChannelWidth);
        Assert.Equal("802.11be", device.Radios[0].Standard);
        Assert.Equal(Fixtures.GetId("switch").ToString(), device.UplinkDeviceId);
    }

    [Fact]
    public async Task WhenTheSiteIsPolled_ThenNetworksHaveSubnetVlanAndZoneName()
    {
        // Arrange
        var zones = JsonNode.Parse(Fixtures.Read("firewall-zones.json"))!["data"]!.AsArray();
        var iotDetail = JsonNode.Parse(Fixtures.Read($"network-{Fixtures.GetId("iotNetwork")}.json"))!;
        var expectedZoneName = zones.Single(zone => zone!["id"]!.GetValue<string>() == iotDetail["zoneId"]!.GetValue<string>())!["name"]!.GetValue<string>();

        // Act
        var snapshot = await Fixtures.PollAsync(Fixtures.CreateHandler());

        // Assert
        var network = snapshot.Networks.Single(candidate => candidate.Id == Fixtures.GetId("iotNetwork").ToString());
        Assert.Equal(40, network.VlanId);
        Assert.Equal("10.0.1.0/24", network.Subnet?.ToString());
        Assert.Equal(expectedZoneName, network.FirewallZoneName);
        Assert.False(network.IsDefault);
        Assert.True(network.IsEnabled);
        Assert.Single(snapshot.Networks, candidate => candidate.IsDefault);
    }

    [Fact]
    public async Task WhenTheSiteIsPolled_ThenWifiNetworksReferenceTheirNetwork()
    {
        // Arrange
        var handler = Fixtures.CreateHandler();

        // Act
        var snapshot = await Fixtures.PollAsync(handler);

        // Assert
        Assert.Equal(3, snapshot.WifiNetworks.Count);
        var networkIds = snapshot.Networks.Select(network => (string?)network.Id).ToHashSet();
        Assert.All(snapshot.WifiNetworks, wifi => Assert.Contains(wifi.NetworkId, networkIds));
        var first = snapshot.WifiNetworks.Single(wifi => wifi.Ssid == "Wifi 01");
        Assert.Equal(UniFiWifiSecurityType.Wpa3Personal, first.SecurityType);
        Assert.Equal(["2.4GHz", "5GHz", "6GHz"], first.Bands);
        var joinedNetwork = snapshot.Networks.Single(network => network.Id == first.NetworkId);
        Assert.Equal(joinedNetwork.Name, first.NetworkName);
        Assert.Equal(joinedNetwork.VlanId, first.VlanId);
        Assert.Empty(first.PresharedKeyNetworkIds);
        Assert.DoesNotContain(handler.Requests, request => request.Path.Contains("/wifi/broadcasts/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenAWifiUsesTheNativeNetwork_ThenItReferencesTheDefaultNetwork()
    {
        // Arrange
        var broadcasts = JsonNode.Parse(Fixtures.Read("wifi-broadcasts.json"))!;
        var first = broadcasts["data"]!.AsArray()[0]!;
        first["network"] = new JsonObject { ["type"] = "NATIVE" };
        first["securityConfiguration"] = new JsonObject
        {
            ["type"] = "WPA2_PERSONAL",
            ["presharedKeyNetworkIds"] = new JsonArray(new JsonObject { ["type"] = "NATIVE" }, new JsonObject { ["type"] = "SPECIFIC", ["networkId"] = Fixtures.GetId("guestNetwork").ToString() })
        };
        var handler = Fixtures.CreateHandler().Override($"/sites/{SiteId}/wifi/broadcasts", HttpStatusCode.OK, broadcasts.ToJsonString());

        // Act
        var snapshot = await Fixtures.PollAsync(handler);

        // Assert
        var defaultNetworkId = Fixtures.GetId("defaultNetwork").ToString();
        var wifi = snapshot.WifiNetworks.Single(candidate => candidate.Ssid == "Wifi 01");
        Assert.Equal(defaultNetworkId, wifi.NetworkId);
        Assert.Equal([defaultNetworkId, Fixtures.GetId("guestNetwork").ToString()], wifi.PresharedKeyNetworkIds);
    }

    [Fact]
    public async Task WhenAnAccessPointHasTwoRadiosOnOneBand_ThenBothAreMappedWithUniqueKeys()
    {
        // Arrange
        var accessPointId = Fixtures.GetId("accessPoint");
        var detail = JsonNode.Parse(Fixtures.Read($"device-{accessPointId}.json"))!.AsObject();
        var radios = detail["interfaces"]!["radios"]!.AsArray();
        radios.Add(JsonNode.Parse(radios[1]!.ToJsonString()));
        var handler = Fixtures.CreateHandler().Override($"/sites/{SiteId}/devices/{accessPointId}", HttpStatusCode.OK, detail.ToJsonString());

        // Act
        var snapshot = await Fixtures.PollAsync(handler);

        // Assert
        var device = snapshot.Devices.Single(candidate => candidate.Id == accessPointId.ToString());
        Assert.Equal(["2.4GHz", "5GHz", "6GHz", "5GHz 2"], device.Radios.Select(radio => radio.Key));
        Assert.Equal(["2.4GHz", "5GHz", "6GHz", "5GHz"], device.Radios.Select(radio => radio.Band));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not a MAC address")]
    public async Task WhenADeviceHasNoValidMacAddress_ThenPollingThrowsAResponseException(string? macAddress)
    {
        // Arrange
        var overviews = JsonNode.Parse(Fixtures.Read("devices.json"))!;
        var overview = overviews["data"]!.AsArray()[0]!.AsObject();
        overview.Remove("macAddress");
        if (macAddress is not null)
        {
            overview["macAddress"] = macAddress;
        }

        var handler = Fixtures.CreateHandler().Override($"/sites/{SiteId}/devices", HttpStatusCode.OK, overviews.ToJsonString());

        // Act & Assert
        var exception = await Assert.ThrowsAsync<UniFiResponseException>(() => Fixtures.PollAsync(handler));
        Assert.Equal("devices", exception.Endpoint);
        Assert.Contains("no valid MAC address", exception.Message);
    }

    [Fact]
    public async Task WhenAnOfflineDeviceHasNoUplink_ThenItIsNotTakenForTheGateway()
    {
        // Arrange
        var accessPointId = Fixtures.GetId("accessPoint");
        var detail = JsonNode.Parse(Fixtures.Read($"device-{accessPointId}.json"))!.AsObject();
        detail["state"] = "OFFLINE";
        detail.Remove("uplink");
        var overviews = JsonNode.Parse(Fixtures.Read("devices.json"))!;
        foreach (var overview in overviews["data"]!.AsArray())
        {
            if (overview!["id"]!.GetValue<string>() == accessPointId.ToString())
            {
                overview["state"] = "OFFLINE";
            }
        }

        var handler = Fixtures.CreateHandler()
            .Override($"/sites/{SiteId}/devices", HttpStatusCode.OK, overviews.ToJsonString())
            .Override($"/sites/{SiteId}/devices/{accessPointId}", HttpStatusCode.OK, detail.ToJsonString());

        // Act
        var snapshot = await Fixtures.PollAsync(handler);

        // Assert
        var accessPoint = snapshot.Devices.Single(device => device.Id == accessPointId.ToString());
        Assert.Equal(UniFiDeviceKind.AccessPoint, accessPoint.Kind);
        Assert.False(accessPoint.IsConnected);
        Assert.Equal(UniFiDeviceState.Offline, accessPoint.State);
        Assert.Equal(Fixtures.GetId("gateway").ToString(), Assert.Single(snapshot.Devices, device => device.Kind == UniFiDeviceKind.Gateway).Id);
    }

    [Fact]
    public async Task WhenTwoOnlineDevicesHaveNoUplinkAndNoGatewayFeature_ThenNeitherIsTakenForTheGateway()
    {
        // Arrange
        var switchId = Fixtures.GetId("switch");
        var detail = JsonNode.Parse(Fixtures.Read($"device-{switchId}.json"))!.AsObject();
        detail.Remove("uplink");
        var handler = Fixtures.CreateHandler().Override($"/sites/{SiteId}/devices/{switchId}", HttpStatusCode.OK, detail.ToJsonString());

        // Act
        var snapshot = await Fixtures.PollAsync(handler);

        // Assert
        Assert.Equal(UniFiDeviceKind.Switch, snapshot.Devices.Single(device => device.Id == switchId.ToString()).Kind);
        Assert.Equal(UniFiDeviceKind.Switch, snapshot.Devices.Single(device => device.Id == Fixtures.GetId("gateway").ToString()).Kind);
        Assert.DoesNotContain(snapshot.Devices, device => device.Kind == UniFiDeviceKind.Gateway);
    }

    [Fact]
    public async Task WhenOneDevicesStatisticsFail_ThenThePollSucceedsWithNullStatisticsForIt()
    {
        // Arrange
        var switchId = Fixtures.GetId("switch");
        var handler = Fixtures.CreateHandler().Override($"/sites/{SiteId}/devices/{switchId}/statistics/latest", HttpStatusCode.NotFound, """{"statusCode":404,"code":"api.not-found","message":"Not found"}""");

        // Act
        var snapshot = await Fixtures.PollAsync(handler);

        // Assert
        var device = snapshot.Devices.Single(candidate => candidate.Id == switchId.ToString());
        Assert.Null(device.Uptime);
        Assert.Null(device.CpuUtilization);
        Assert.Null(device.UplinkTransmitRate);
        Assert.NotEmpty(device.Ports);
        Assert.NotNull(snapshot.Devices.Single(candidate => candidate.Id == Fixtures.GetId("gateway").ToString()).Uptime);
    }

    [Fact]
    public async Task WhenAListFails_ThenThePollFails()
    {
        // Arrange
        var handler = Fixtures.CreateHandler().Override($"/sites/{SiteId}/networks", HttpStatusCode.InternalServerError, "{}");

        // Act & Assert
        await Assert.ThrowsAsync<UniFiResponseException>(() => Fixtures.PollAsync(handler));
    }

    [Fact]
    public async Task WhenThePollIsCanceled_ThenItIsNotTurnedIntoMissingDetails()
    {
        // Arrange
        var handler = Fixtures.CreateHandler();
        using var connection = Fixtures.CreateConnection(handler);
        using var source = new CancellationTokenSource();
        await source.CancelAsync();

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => UniFiPoller.PollAsync(connection, Fixtures.Site, source.Token));
    }

    [Fact]
    public async Task WhenAClientHasAnUnknownType_ThenItsMacAddressIsStillRead()
    {
        // Arrange
        var clients = JsonNode.Parse(Fixtures.Read("clients.json"))!;
        var data = clients["data"]!.AsArray();
        var expectedCount = data.Count(client => client!["macAddress"] is not null) + 1;
        data.Add(new JsonObject
        {
            ["type"] = "SOMETHING_NEW",
            ["id"] = Guid.NewGuid().ToString(),
            ["name"] = "Future client",
            ["macAddress"] = "00:00:5e:00:53:99",
            ["ipAddress"] = "10.0.1.99"
        });
        var handler = Fixtures.CreateHandler().Override($"/sites/{SiteId}/clients", HttpStatusCode.OK, clients.ToJsonString());

        // Act
        var snapshot = await Fixtures.PollAsync(handler);

        // Assert
        var client = Assert.Single(snapshot.Clients, candidate => candidate.MacAddress == "00:00:5E:00:53:99");
        Assert.Null(client.Type);
        Assert.Equal("00:00:5E:00:53:99", client.MacAddress);
        Assert.Equal("10.0.1.99", client.IpAddress);
        Assert.Equal(expectedCount, snapshot.Clients.Count);
        Assert.Equal(0, snapshot.RemoteClientCount);
    }

    [Fact]
    public async Task WhenListsSpanSeveralPages_ThenEveryListIsReadCompletely()
    {
        // Arrange
        var handler = Fixtures.CreateHandler(maxPageSize: 2);

        // Act
        var snapshot = await Fixtures.PollAsync(handler);

        // Assert
        Assert.Equal(5, snapshot.Devices.Count);
        Assert.Equal(3, snapshot.Networks.Count);
        Assert.Equal(3, snapshot.WifiNetworks.Count);
        Assert.Equal(49, snapshot.Clients.Count);
        Assert.All(snapshot.Networks, network => Assert.Equal("Internal", network.FirewallZoneName));
    }

    [Fact]
    public async Task WhenAClientHasNoMacAddress_ThenItIsCountedAsRemoteClient()
    {
        // Arrange
        var clients = JsonNode.Parse(Fixtures.Read("clients.json"))!;
        var data = clients["data"]!.AsArray();
        var expectedCount = data.Count;
        data.Add(new JsonObject { ["type"] = "VPN", ["id"] = Guid.NewGuid().ToString(), ["name"] = "Remote", ["ipAddress"] = "10.0.99.2" });
        var handler = Fixtures.CreateHandler().Override($"/sites/{SiteId}/clients", HttpStatusCode.OK, clients.ToJsonString());

        // Act
        var snapshot = await Fixtures.PollAsync(handler);

        // Assert
        Assert.Equal(expectedCount, snapshot.Clients.Count);
        Assert.Equal(1, snapshot.RemoteClientCount);
    }

    [Fact]
    public async Task WhenADeviceHasTheGatewayFeature_ThenAnUplinkFreeDeviceIsNotPromotedToGateway()
    {
        // Arrange
        var gatewayId = Fixtures.GetId("gateway");
        var overviews = JsonNode.Parse(Fixtures.Read("devices.json"))!;
        var gateway = overviews["data"]!.AsArray().Single(device => device!["id"]!.GetValue<string>() == gatewayId.ToString())!;
        gateway["features"] = new JsonArray("gateway", "switching");
        var switchId = Fixtures.GetId("switch");
        var detail = JsonNode.Parse(Fixtures.Read($"device-{switchId}.json"))!.AsObject();
        detail.Remove("uplink");
        var handler = Fixtures.CreateHandler()
            .Override($"/sites/{SiteId}/devices", HttpStatusCode.OK, overviews.ToJsonString())
            .Override($"/sites/{SiteId}/devices/{switchId}", HttpStatusCode.OK, detail.ToJsonString());

        // Act
        var snapshot = await Fixtures.PollAsync(handler);

        // Assert
        Assert.Equal(gatewayId.ToString(), Assert.Single(snapshot.Devices, device => device.Kind == UniFiDeviceKind.Gateway).Id);
        Assert.Equal(UniFiDeviceKind.Switch, snapshot.Devices.Single(device => device.Id == switchId.ToString()).Kind);
    }

    [Fact]
    public async Task WhenADeviceHasAnUnknownState_ThenItPollsWithNullStateAndIsNotConnected()
    {
        // Arrange
        var switchId = Fixtures.GetId("switch");
        var overviews = JsonNode.Parse(Fixtures.Read("devices.json"))!;
        overviews["data"]!.AsArray().Single(device => device!["id"]!.GetValue<string>() == switchId.ToString())!["state"] = "SOMETHING_NEW";
        var handler = Fixtures.CreateHandler().Override($"/sites/{SiteId}/devices", HttpStatusCode.OK, overviews.ToJsonString());

        // Act
        var snapshot = await Fixtures.PollAsync(handler);

        // Assert
        var device = snapshot.Devices.Single(candidate => candidate.Id == switchId.ToString());
        Assert.Null(device.State);
        Assert.False(device.IsConnected);
    }

    [Fact]
    public async Task WhenAWifiHasAnUnknownSecurityType_ThenItPollsWithoutFailing()
    {
        // Arrange
        var broadcasts = JsonNode.Parse(Fixtures.Read("wifi-broadcasts.json"))!;
        broadcasts["data"]!.AsArray()[0]!["securityConfiguration"] = new JsonObject { ["type"] = "WPA9_FUTURE" };
        var handler = Fixtures.CreateHandler().Override($"/sites/{SiteId}/wifi/broadcasts", HttpStatusCode.OK, broadcasts.ToJsonString());

        // Act
        var snapshot = await Fixtures.PollAsync(handler);

        // Assert
        Assert.Equal(3, snapshot.WifiNetworks.Count);
        Assert.Null(snapshot.WifiNetworks.Single(wifi => wifi.Ssid == "Wifi 01").SecurityType);
    }

    [Fact]
    public async Task WhenAnAccessPointHasTwoRadiosOnOneBand_ThenThatBandHasNoRetries()
    {
        // Arrange
        var accessPointId = Fixtures.GetId("accessPoint");
        var detail = JsonNode.Parse(Fixtures.Read($"device-{accessPointId}.json"))!.AsObject();
        var radios = detail["interfaces"]!["radios"]!.AsArray();
        radios.Add(JsonNode.Parse(radios[1]!.ToJsonString()));
        var statistics = JsonNode.Parse(Fixtures.Read($"device-statistics-{accessPointId}.json"))!.AsObject();
        statistics["interfaces"]!["radios"]!.AsArray().Add(new JsonObject { ["frequencyGHz"] = 5, ["txRetriesPct"] = 42.0 });
        var handler = Fixtures.CreateHandler()
            .Override($"/sites/{SiteId}/devices/{accessPointId}", HttpStatusCode.OK, detail.ToJsonString())
            .Override($"/sites/{SiteId}/devices/{accessPointId}/statistics/latest", HttpStatusCode.OK, statistics.ToJsonString());

        // Act
        var snapshot = await Fixtures.PollAsync(handler);

        // Assert
        var device = snapshot.Devices.Single(candidate => candidate.Id == accessPointId.ToString());
        var retries = device.Radios.ToDictionary(radio => radio.Key, radio => radio.TransmitRetries);
        Assert.Null(retries["5GHz"]);
        Assert.Null(retries["5GHz 2"]);
        Assert.Equal(0.25m, retries["2.4GHz"]);
        Assert.Equal(0.106m, retries["6GHz"]);
    }

    [Fact]
    public async Task WhenTheGatewayDetailFails_ThenItsKindIsNullAndNoDeviceIsTakenForTheGateway()
    {
        // Arrange
        var gatewayId = Fixtures.GetId("gateway");
        var handler = Fixtures.CreateHandler().Override($"/sites/{SiteId}/devices/{gatewayId}", HttpStatusCode.NotFound, """{"statusCode":404,"code":"api.not-found","message":"Not found"}""");

        // Act
        var snapshot = await Fixtures.PollAsync(handler);

        // Assert
        Assert.Null(snapshot.Devices.Single(device => device.Id == gatewayId.ToString()).Kind);
        Assert.Equal(UniFiDeviceKind.Switch, snapshot.Devices.Single(device => device.Id == Fixtures.GetId("switch").ToString()).Kind);
        Assert.Equal(UniFiDeviceKind.AccessPoint, snapshot.Devices.Single(device => device.Id == Fixtures.GetId("accessPoint").ToString()).Kind);
        Assert.DoesNotContain(snapshot.Devices, device => device.Kind == UniFiDeviceKind.Gateway);
    }

    [Fact]
    public async Task WhenADeviceDetailAnswers401_ThenThePollFailsWithTheRejectedApiKey()
    {
        // Arrange
        var switchId = Fixtures.GetId("switch");
        var handler = Fixtures.CreateHandler().Override($"/sites/{SiteId}/devices/{switchId}", HttpStatusCode.Unauthorized, """{"statusCode":401,"code":"api.authentication.missing-credentials","message":"Missing credentials"}""");

        // Act & Assert
        await Assert.ThrowsAsync<UniFiAuthenticationException>(() => Fixtures.PollAsync(handler));
    }

    [Fact]
    public async Task WhenADeviceDetailAnswers403_ThenThePollSucceedsWithoutItsDetail()
    {
        // Arrange
        var switchId = Fixtures.GetId("switch");
        var handler = Fixtures.CreateHandler().Override($"/sites/{SiteId}/devices/{switchId}", HttpStatusCode.Forbidden, """{"statusCode":403,"code":"api.forbidden","message":"Forbidden"}""");

        // Act
        var snapshot = await Fixtures.PollAsync(handler);

        // Assert
        var device = snapshot.Devices.Single(candidate => candidate.Id == switchId.ToString());
        Assert.Empty(device.Ports);
        Assert.NotNull(device.Uptime);
    }

    [Fact]
    public async Task WhenAClientHasNoType_ThenItsTypeIsNull()
    {
        // Arrange
        var clients = JsonNode.Parse(Fixtures.Read("clients.json"))!;
        clients["data"]!.AsArray().Add(new JsonObject
        {
            ["id"] = Guid.NewGuid().ToString(),
            ["name"] = "Typeless client",
            ["macAddress"] = "00:00:5e:00:53:98"
        });
        var handler = Fixtures.CreateHandler().Override($"/sites/{SiteId}/clients", HttpStatusCode.OK, clients.ToJsonString());

        // Act
        var snapshot = await Fixtures.PollAsync(handler);

        // Assert
        Assert.Null(Assert.Single(snapshot.Clients, client => client.MacAddress == "00:00:5E:00:53:98").Type);
    }
}
