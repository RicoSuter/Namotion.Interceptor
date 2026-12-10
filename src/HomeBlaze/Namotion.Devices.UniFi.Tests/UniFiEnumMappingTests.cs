using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.UniFi.Client;
using Namotion.Devices.UniFi.Client.Generated.Models;
using Namotion.Devices.UniFi.Model;
using Namotion.Devices.UniFi.Tests.Testing;
using Xunit;

namespace Namotion.Devices.UniFi.Tests;

public class UniFiEnumMappingTests
{
    private static readonly Guid SiteId = Fixtures.GetId("siteId");
    private static readonly Guid SwitchId = Fixtures.GetId("switch");

    private static async Task<UniFiSnapshot> PollAsync(FixtureHandler handler)
    {
        using var connection = new UniFiConnection(handler, "unifi.test", "test-key", NullLogger.Instance);
        return await UniFiPoller.PollAsync(connection, SiteId, CancellationToken.None);
    }

    private static async Task<DeviceInfo> PollSwitchAsync(string? deviceState = null, Action<JsonObject>? changePort = null)
    {
        var handler = Fixtures.CreateHandler();
        if (deviceState is not null)
        {
            var overviews = JsonNode.Parse(Fixtures.Read("devices.json"))!;
            overviews["data"]!.AsArray().Single(device => device!["id"]!.GetValue<string>() == SwitchId.ToString())!["state"] = deviceState;
            handler.Override($"/sites/{SiteId}/devices", HttpStatusCode.OK, overviews.ToJsonString());
        }

        if (changePort is not null)
        {
            var detail = JsonNode.Parse(Fixtures.Read($"device-{SwitchId}.json"))!;
            changePort(detail["interfaces"]!["ports"]!.AsArray()[0]!.AsObject());
            handler.Override($"/sites/{SiteId}/devices/{SwitchId}", HttpStatusCode.OK, detail.ToJsonString());
        }

        var snapshot = await PollAsync(handler);
        return snapshot.Devices.Single(device => device.Id == SwitchId.ToString());
    }

    [Theory]
    [InlineData("ONLINE", UniFiDeviceState.Online)]
    [InlineData("OFFLINE", UniFiDeviceState.Offline)]
    [InlineData("PENDING_ADOPTION", UniFiDeviceState.PendingAdoption)]
    [InlineData("UPDATING", UniFiDeviceState.Updating)]
    [InlineData("GETTING_READY", UniFiDeviceState.GettingReady)]
    [InlineData("ADOPTING", UniFiDeviceState.Adopting)]
    [InlineData("DELETING", UniFiDeviceState.Deleting)]
    [InlineData("CONNECTION_INTERRUPTED", UniFiDeviceState.ConnectionInterrupted)]
    [InlineData("ISOLATED", UniFiDeviceState.Isolated)]
    [InlineData("U5G_INCORRECT_TOPOLOGY", UniFiDeviceState.IncorrectTopology)]
    public async Task WhenADeviceHasAKnownState_ThenItIsMappedToTheEnum(string apiState, UniFiDeviceState expected)
    {
        // Arrange & Act
        var device = await PollSwitchAsync(deviceState: apiState);

        // Assert
        Assert.Equal(expected, device.State);
        Assert.Equal(expected == UniFiDeviceState.Online, device.IsConnected);
    }

    [Theory]
    [InlineData("UNKNOWN")]
    [InlineData("SOMETHING_NEW")]
    public async Task WhenADeviceHasAnUnknownState_ThenTheStateIsNull(string apiState)
    {
        // Arrange & Act
        var device = await PollSwitchAsync(deviceState: apiState);

        // Assert
        Assert.Null(device.State);
        Assert.False(device.IsConnected);
    }

    [Theory]
    [InlineData("UP", UniFiPortState.Up)]
    [InlineData("DOWN", UniFiPortState.Down)]
    public async Task WhenAPortHasAKnownState_ThenItIsMappedToTheEnum(string apiState, UniFiPortState expected)
    {
        // Arrange & Act
        var device = await PollSwitchAsync(changePort: port => port["state"] = apiState);

        // Assert
        Assert.Equal(expected, device.Ports.Single(port => port.Index == 1).State);
    }

    [Theory]
    [InlineData("UNKNOWN")]
    [InlineData("SOMETHING_NEW")]
    public async Task WhenAPortHasAnUnknownState_ThenTheStateIsNull(string apiState)
    {
        // Arrange & Act
        var device = await PollSwitchAsync(changePort: port => port["state"] = apiState);

        // Assert
        Assert.Null(device.Ports.Single(port => port.Index == 1).State);
    }

    [Theory]
    [InlineData("UP", UniFiPoEState.Up)]
    [InlineData("DOWN", UniFiPoEState.Down)]
    [InlineData("LIMITED", UniFiPoEState.Limited)]
    [InlineData("UNKNOWN", null)]
    [InlineData("SOMETHING_NEW", null)]
    public async Task WhenAPortHasAPoEState_ThenItIsMappedToTheEnumOrNull(string apiState, UniFiPoEState? expected)
    {
        // Arrange & Act
        var device = await PollSwitchAsync(changePort: port => port["poe"]!["state"] = apiState);

        // Assert
        Assert.Equal(expected, device.Ports.Single(port => port.Index == 1).PoEState);
    }

    [Theory]
    [InlineData("RJ45", UniFiPortConnector.Rj45)]
    [InlineData("SFP", UniFiPortConnector.Sfp)]
    [InlineData("SFPPLUS", UniFiPortConnector.SfpPlus)]
    [InlineData("SFP28", UniFiPortConnector.Sfp28)]
    [InlineData("QSFP28", UniFiPortConnector.Qsfp28)]
    [InlineData("SOMETHING_NEW", null)]
    public async Task WhenAPortHasAConnector_ThenItIsMappedToTheEnumOrNull(string apiConnector, UniFiPortConnector? expected)
    {
        // Arrange & Act
        var device = await PollSwitchAsync(changePort: port => port["connector"] = apiConnector);

        // Assert
        Assert.Equal(expected, device.Ports.Single(port => port.Index == 1).Connector);
    }

    [Theory]
    [InlineData("WIRED", UniFiClientConnectionType.Wired)]
    [InlineData("WIRELESS", UniFiClientConnectionType.Wireless)]
    [InlineData("VPN", UniFiClientConnectionType.Vpn)]
    [InlineData("TELEPORT", UniFiClientConnectionType.Teleport)]
    [InlineData("SOMETHING_NEW", null)]
    public void WhenAClientHasAType_ThenItIsMappedToTheEnumOrNull(string apiType, UniFiClientConnectionType? expected)
    {
        // Arrange
        var overview = new ClientOverview { Type = apiType };
        overview.AdditionalData["macAddress"] = "aa:bb:cc:dd:ee:ff";

        // Act
        var (clients, _) = UniFiClientMapper.Map([overview]);

        // Assert
        Assert.Equal(expected, Assert.Single(clients).Type);
    }

    [Theory]
    [InlineData("OPEN", UniFiWifiSecurityType.Open)]
    [InlineData("WPA2_PERSONAL", UniFiWifiSecurityType.Wpa2Personal)]
    [InlineData("WPA2_ENTERPRISE", UniFiWifiSecurityType.Wpa2Enterprise)]
    [InlineData("WPA3_PERSONAL", UniFiWifiSecurityType.Wpa3Personal)]
    [InlineData("WPA3_ENTERPRISE", UniFiWifiSecurityType.Wpa3Enterprise)]
    [InlineData("WPA2_WPA3_PERSONAL", UniFiWifiSecurityType.Wpa2Wpa3Personal)]
    [InlineData("WPA2_WPA3_ENTERPRISE", UniFiWifiSecurityType.Wpa2Wpa3Enterprise)]
    [InlineData("WPA9_FUTURE", null)]
    public async Task WhenAWifiHasASecurityType_ThenItIsMappedToTheEnumOrNull(string apiType, UniFiWifiSecurityType? expected)
    {
        // Arrange
        var broadcasts = JsonNode.Parse(Fixtures.Read("wifi-broadcasts.json"))!;
        broadcasts["data"]!.AsArray()[0]!["securityConfiguration"] = new JsonObject { ["type"] = apiType };
        var handler = Fixtures.CreateHandler().Override($"/sites/{SiteId}/wifi/broadcasts", HttpStatusCode.OK, broadcasts.ToJsonString());

        // Act
        var snapshot = await PollAsync(handler);

        // Assert
        Assert.Equal(expected, snapshot.WifiNetworks.Single(wifi => wifi.Ssid == "Wifi 01").SecurityType);
    }

    [Fact]
    public async Task WhenAPortIsDown_ThenItsSpeedIsNull()
    {
        // Arrange & Act
        var device = await PollSwitchAsync(changePort: port =>
        {
            port["state"] = "DOWN";
            port["speedMbps"] = 10;
        });

        // Assert
        var port = device.Ports.Single(candidate => candidate.Index == 1);
        Assert.Equal(UniFiPortState.Down, port.State);
        Assert.Null(port.Speed);
    }
}
