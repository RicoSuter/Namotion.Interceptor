using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Kiota.Abstractions.Authentication;
using Microsoft.Kiota.Http.HttpClientLibrary;
using Namotion.Devices.UniFi.Client.Generated;
using Namotion.Devices.UniFi.Client.Generated.Models;
using Namotion.Devices.UniFi.Tests.Testing;
using Xunit;

namespace Namotion.Devices.UniFi.Tests.Client;

public class GeneratedClientTests
{
    private static readonly Guid SiteId = Fixtures.GetId("siteId");

    private static UniFiApiClient CreateClient(HttpMessageHandler handler)
    {
        var authenticationProvider = new ApiKeyAuthenticationProvider("test-key", "X-API-Key", ApiKeyAuthenticationProvider.KeyLocation.Header);
        var adapter = new HttpClientRequestAdapter(authenticationProvider, httpClient: new HttpClient(handler))
        {
            BaseUrl = "https://unifi.test/proxy/network/integration"
        };
        return new UniFiApiClient(adapter);
    }

    [Fact]
    public async Task WhenClientsAreRead_ThenWiredAndWirelessClientsParseToTheirTypes()
    {
        // Arrange
        var clientsFixture = JsonNode.Parse(Fixtures.Read("clients.json"))!["data"]!.AsArray();
        var expectedWired = clientsFixture.Count(client => client!["type"]!.GetValue<string>() == "WIRED");
        var expectedWireless = clientsFixture.Count(client => client!["type"]!.GetValue<string>() == "WIRELESS");
        var client = CreateClient(Fixtures.CreateHandler());

        // Act
        var page = await client.V1.Sites[SiteId].Clients.GetAsync(configuration => configuration.QueryParameters.Limit = 200);

        // Assert
        Assert.NotNull(page?.Data);
        Assert.True(expectedWired > 0 && expectedWireless > 0);
        Assert.Equal(expectedWired, page.Data.OfType<WiredClientOverview>().Count());
        Assert.Equal(expectedWireless, page.Data.OfType<WirelessClientOverview>().Count());

        var wireless = page.Data.OfType<WirelessClientOverview>().First();
        Assert.NotNull(wireless.MacAddress);
        Assert.NotNull(wireless.IpAddress);
        Assert.NotNull(wireless.UplinkDeviceId);
        Assert.NotNull(wireless.ConnectedAt);
    }

    [Fact]
    public async Task WhenASwitchWithPoEPortsIsRead_ThenTheNumericPoETypeParses()
    {
        // Arrange
        var client = CreateClient(Fixtures.CreateHandler());

        // Act
        var device = await client.V1.Sites[SiteId].Devices[Fixtures.GetId("switch")].GetAsync();

        // Assert
        Assert.NotNull(device?.Interfaces?.Ports);
        Assert.NotEmpty(device.Interfaces.Ports);
        Assert.Contains(device.Interfaces.Ports, port => port.Poe is not null);
    }

    [Fact]
    public async Task WhenADeviceReportsAnUnknownState_ThenItParsesWithoutState()
    {
        // Arrange
        var device = JsonNode.Parse(Fixtures.Read($"device-{Fixtures.GetId("switch")}.json"))!;
        device["state"] = "SOMETHING_NEW";
        var handler = Fixtures.CreateHandler()
            .Override($"/sites/{SiteId}/devices/{Fixtures.GetId("switch")}", HttpStatusCode.OK, device.ToJsonString());
        var client = CreateClient(handler);

        // Act
        var result = await client.V1.Sites[SiteId].Devices[Fixtures.GetId("switch")].GetAsync();

        // Assert
        Assert.NotNull(result);
        Assert.Null(result.State);
    }

    [Fact]
    public async Task WhenAnErrorResponseIsReturned_ThenTheGeneratedErrorCarriesCodeAndMessage()
    {
        // Arrange
        var handler = Fixtures.CreateHandler()
            .Override($"/sites/{SiteId}/clients", HttpStatusCode.Forbidden, """{"statusCode":403,"code":"api.forbidden","message":"Forbidden"}""");
        var client = CreateClient(handler);

        // Act
        var exception = await Assert.ThrowsAsync<Error20Message>(() => client.V1.Sites[SiteId].Clients.GetAsync());

        // Assert
        Assert.Equal("api.forbidden", exception.Code);
        Assert.Equal("Forbidden", exception.Message);
    }

    [Fact]
    public async Task WhenAGatewayManagedNetworkIsRead_ThenItsIpv4ConfigurationParses()
    {
        // Arrange
        var client = CreateClient(Fixtures.CreateHandler());

        // Act
        var network = await client.V1.Sites[SiteId].Networks[Fixtures.GetId("iotNetwork")].GetAsync();

        // Assert
        var gatewayManaged = Assert.IsType<GatewayManagedNetworkDetails>(network);
        Assert.Equal(24, gatewayManaged.Ipv4Configuration?.PrefixLength);
        Assert.Equal(40, gatewayManaged.VlanId);
    }
}
