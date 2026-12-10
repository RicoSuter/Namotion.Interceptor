using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.UniFi.Client;
using Namotion.Devices.UniFi.Client.Generated.Models;
using Namotion.Devices.UniFi.Tests.Testing;
using Xunit;

namespace Namotion.Devices.UniFi.Tests;

public class UniFiConnectionTests
{
    private static readonly Guid SiteId = Fixtures.GetId("siteId");

    private static UniFiConnection CreateConnection(HttpMessageHandler handler) =>
        new(handler, "unifi.test", "test-key", NullLogger.Instance);

    [Fact]
    public async Task WhenARequestOtherThanGetIsSent_ThenItThrowsBeforeSending()
    {
        // Arrange
        var handler = Fixtures.CreateHandler();
        using var connection = CreateConnection(handler);

        // Act & Assert
        await Assert.ThrowsAnyAsync<InvalidOperationException>(() => connection.Api.V1.Sites[SiteId].Firewall.Zones.PostAsync(new CreateOrUpdateFirewallZone()));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task WhenTheConsoleRedirects_ThenTheRedirectIsNotFollowed()
    {
        // Arrange
        await using var target = await FakeUniFiConsole.StartAsync();
        await using var console = await FakeUniFiConsole.StartAsync();
        console.Redirects["/proxy/network/integration/v1/info"] = $"https://{target.HostAddress}/proxy/network/integration/v1/info";
        using var connection = UniFiConnection.Create(new UniFiConnectionOptions(console.HostAddress, FakeUniFiConsole.ApiKey, null), NullLogger.Instance);

        // Act
        var exception = await Assert.ThrowsAsync<UniFiResponseException>(() => connection.GetApplicationVersionAsync(CancellationToken.None));

        // Assert
        Assert.Equal(302, exception.StatusCode);
        Assert.Equal(0, target.RequestCount);
    }

    [Fact]
    public async Task WhenClientsSpanTwoPages_ThenAllPagesAreRead()
    {
        // Arrange
        var handler = Fixtures.CreateHandler();
        using var connection = CreateConnection(handler);
        var offsets = new List<int>();

        // Act
        var items = await connection.ReadAllPagesAsync<int>("clients", (offset, limit, _) =>
        {
            offsets.Add(offset);
            Assert.Equal(200, limit);
            IReadOnlyList<int> page = offset == 0 ? Enumerable.Range(0, 200).ToArray() : [200];
            return Task.FromResult<(IReadOnlyList<int>, long)?>((page, 201));
        }, CancellationToken.None);

        // Assert
        Assert.Equal(201, items.Count);
        Assert.Equal([0, 200], offsets);
    }

    [Fact]
    public async Task WhenSitesAreRead_ThenTheSiteOfTheFixtureIsReturned()
    {
        // Arrange
        var handler = Fixtures.CreateHandler();
        using var connection = CreateConnection(handler);

        // Act
        var sites = await connection.GetSitesAsync(CancellationToken.None);
        var version = await connection.GetApplicationVersionAsync(CancellationToken.None);

        // Assert
        Assert.Equal(SiteId, Assert.Single(sites).Id);
        Assert.False(string.IsNullOrEmpty(version));
        Assert.Contains(handler.Requests, request => request.Path.EndsWith("/v1/sites", StringComparison.Ordinal) && request.Query.Contains("limit=200", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenTheConsoleAnswers401_ThenUniFiAuthenticationExceptionIsThrown()
    {
        // Arrange
        var handler = Fixtures.CreateHandler().Override("/sites", HttpStatusCode.Unauthorized, """{"statusCode":401,"code":"api.authentication.missing-credentials","message":"Missing credentials"}""");
        using var connection = CreateConnection(handler);

        // Act & Assert
        await Assert.ThrowsAsync<UniFiAuthenticationException>(() => connection.GetSitesAsync(CancellationToken.None));
    }

    [Fact]
    public async Task WhenTheConsoleAnswers403_ThenUniFiPermissionExceptionNamesTheEndpoint()
    {
        // Arrange
        var handler = Fixtures.CreateHandler().Override($"/sites/{SiteId}/devices", HttpStatusCode.Forbidden, """{"statusCode":403,"code":"api.forbidden","message":"Forbidden"}""");
        using var connection = CreateConnection(handler);

        // Act
        var exception = await Assert.ThrowsAsync<UniFiPermissionException>(() => connection.SendAsync(
            "devices", token => connection.Api.V1.Sites[SiteId].Devices.GetAsync(cancellationToken: token), CancellationToken.None));

        // Assert
        Assert.Equal("devices", exception.Endpoint);
    }

    [Fact]
    public async Task WhenAResponseCannotBeParsed_ThenUniFiResponseExceptionNamesTheEndpoint()
    {
        // Arrange
        var handler = Fixtures.CreateHandler().Override("/sites", HttpStatusCode.OK, "{ this is not json");
        using var connection = CreateConnection(handler);

        // Act
        var exception = await Assert.ThrowsAsync<UniFiResponseException>(() => connection.GetSitesAsync(CancellationToken.None));

        // Assert
        Assert.Equal("sites", exception.Endpoint);
        Assert.Null(exception.StatusCode);
    }

    [Fact]
    public async Task WhenTheConsoleAnswersAnErrorBody_ThenUniFiResponseExceptionCarriesCode()
    {
        // Arrange
        var handler = Fixtures.CreateHandler().Override("/sites", HttpStatusCode.InternalServerError, """{"statusCode":500,"code":"api.internal","message":"Boom"}""");
        using var connection = CreateConnection(handler);

        // Act
        var exception = await Assert.ThrowsAsync<UniFiResponseException>(() => connection.GetSitesAsync(CancellationToken.None));

        // Assert
        Assert.Equal(500, exception.StatusCode);
        Assert.Equal("api.internal", exception.Code);
    }

    [Fact]
    public async Task WhenAListHasAnEmptyPageBeforeTotalCount_ThenPagingStops()
    {
        // Arrange
        using var connection = CreateConnection(Fixtures.CreateHandler());
        var calls = 0;

        // Act
        var items = await connection.ReadAllPagesAsync<int>("clients", (offset, _, _) =>
        {
            calls++;
            IReadOnlyList<int> page = offset == 0 ? Enumerable.Range(0, 200).ToArray() : [];
            return Task.FromResult<(IReadOnlyList<int>, long)?>((page, 500));
        }, CancellationToken.None);

        // Assert
        Assert.Equal(200, items.Count);
        Assert.Equal(2, calls);
    }
}
