using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.UniFi.Client;
using Namotion.Devices.UniFi.Client.Errors;
using Namotion.Devices.UniFi.Client.Generated.Models;
using Namotion.Devices.UniFi.Tests.Testing;
using Namotion.Interceptor.Testing;
using Xunit;

namespace Namotion.Devices.UniFi.Tests.Client;

public class UniFiConnectionTests
{
    private static readonly Guid SiteId = Fixtures.GetId("siteId");

    [Fact]
    public async Task WhenARequestOtherThanGetIsSent_ThenItThrowsBeforeSending()
    {
        // Arrange
        var handler = Fixtures.CreateHandler();
        using var connection = Fixtures.CreateConnection(handler);

        // Act & Assert
        await Assert.ThrowsAnyAsync<InvalidOperationException>(() => connection.Api.V1.Sites[SiteId].Firewall.Zones.PostAsync(new CreateOrUpdateFirewallZone()));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task WhenTheDetailOfAWifiNetworkIsRequested_ThenItThrowsBeforeSending()
    {
        // Arrange
        var handler = Fixtures.CreateHandler();
        using var connection = Fixtures.CreateConnection(handler);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<ReadOnlyViolationException>(() => connection.Api.V1.Sites[SiteId].Wifi.Broadcasts[Guid.NewGuid()].GetAsync());
        Assert.Contains("Wi-Fi passphrases", exception.Message);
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
        Assert.Equal("info", exception.Endpoint);
        Assert.Equal(0, target.RequestCount);
    }

    [Fact]
    public async Task WhenTheResponseBodyStalls_ThenTheRequestTimesOut()
    {
        // Arrange
        var handler = Fixtures.CreateHandler().StallBody("/info");
        using var connection = Fixtures.CreateConnection(handler, requestTimeout: TimeSpan.FromSeconds(1));

        // Act
        var request = connection.GetApplicationVersionAsync(CancellationToken.None);

        // Assert
        var exception = await Assert.ThrowsAsync<TaskCanceledException>(() => request.WaitAsync(TestTimeouts.Default));
        Assert.IsType<TimeoutException>(exception.InnerException);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhenTheResponseBodyIsLargerThanTheLimit_ThenTheRequestFailsWithAResponseError(bool isLengthKnown)
    {
        // Arrange
        var handler = Fixtures.CreateHandler().OversizeBody("/info", isLengthKnown);
        using var connection = Fixtures.CreateConnection(handler);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<UniFiResponseException>(() => connection.GetApplicationVersionAsync(CancellationToken.None));
        Assert.Equal("info", exception.Endpoint);
        Assert.Null(exception.StatusCode);
        Assert.Equal("The body is larger than 32 MB.", exception.Detail);
    }

    [Fact]
    public async Task WhenClientsSpanTwoPages_ThenAllPagesAreRead()
    {
        // Arrange
        var handler = Fixtures.CreateHandler();
        using var connection = Fixtures.CreateConnection(handler);
        var offsets = new List<int>();

        // Act
        var items = await connection.ReadAllPagesAsync<int>("clients", (offset, limit, _) =>
        {
            offsets.Add(offset);
            Assert.Equal(200, limit);
            IReadOnlyList<int> page = offset == 0 ? Enumerable.Range(0, 200).ToArray() : [200];
            return Task.FromResult<(IReadOnlyList<int>, long?, long?)?>((page, offset, 201));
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
        using var connection = Fixtures.CreateConnection(handler);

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
        using var connection = Fixtures.CreateConnection(handler);

        // Act & Assert
        await Assert.ThrowsAsync<UniFiAuthenticationException>(() => connection.GetSitesAsync(CancellationToken.None));
    }

    [Fact]
    public async Task WhenTheConsoleAnswers403_ThenUniFiPermissionExceptionNamesTheEndpoint()
    {
        // Arrange
        var handler = Fixtures.CreateHandler().Override($"/sites/{SiteId}/devices", HttpStatusCode.Forbidden, """{"statusCode":403,"code":"api.forbidden","message":"Forbidden"}""");
        using var connection = Fixtures.CreateConnection(handler);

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
        using var connection = Fixtures.CreateConnection(handler);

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
        using var connection = Fixtures.CreateConnection(handler);

        // Act
        var exception = await Assert.ThrowsAsync<UniFiResponseException>(() => connection.GetSitesAsync(CancellationToken.None));

        // Assert
        Assert.Equal(500, exception.StatusCode);
        Assert.Equal("api.internal", exception.Code);
        Assert.Contains("Boom", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenAListHasAnEmptyPageBeforeTotalCount_ThenPagingStops()
    {
        // Arrange
        using var connection = Fixtures.CreateConnection(Fixtures.CreateHandler());
        var calls = 0;

        // Act
        var items = await connection.ReadAllPagesAsync<int>("clients", (offset, _, _) =>
        {
            calls++;
            IReadOnlyList<int> page = offset == 0 ? Enumerable.Range(0, 200).ToArray() : [];
            return Task.FromResult<(IReadOnlyList<int>, long?, long?)?>((page, offset, 500));
        }, CancellationToken.None);

        // Assert
        Assert.Equal(200, items.Count);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task WhenAPageReportsAnotherOffsetThanRequested_ThenPagingFails()
    {
        // Arrange
        using var connection = Fixtures.CreateConnection(Fixtures.CreateHandler());
        var calls = 0;

        // Act
        var reading = connection.ReadAllPagesAsync<int>("clients", (_, _, _) =>
        {
            calls++;
            IReadOnlyList<int> page = Enumerable.Range(0, 200).ToArray();
            return Task.FromResult<(IReadOnlyList<int>, long?, long?)?>((page, 0, null));
        }, CancellationToken.None);

        // Assert
        var exception = await Assert.ThrowsAsync<UniFiResponseException>(() => reading);
        Assert.Equal("clients", exception.Endpoint);
        Assert.Contains("offset 0 when asked for offset 200", exception.Message, StringComparison.Ordinal);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task WhenAListDoesNotEndWithinTheMaximumPageCount_ThenPagingFails()
    {
        // Arrange
        using var connection = Fixtures.CreateConnection(Fixtures.CreateHandler());
        var calls = 0;

        // Act
        var reading = connection.ReadAllPagesAsync<int>("clients", (offset, _, _) =>
        {
            calls++;
            IReadOnlyList<int> page = Enumerable.Range(offset, 200).ToArray();
            return Task.FromResult<(IReadOnlyList<int>, long?, long?)?>((page, null, null));
        }, CancellationToken.None);

        // Assert
        var exception = await Assert.ThrowsAsync<UniFiResponseException>(() => reading);
        Assert.Contains($"does not end within {UniFiConnection.MaxPageCount} pages", exception.Message, StringComparison.Ordinal);
        Assert.Equal(UniFiConnection.MaxPageCount, calls);
    }

    [Fact]
    public async Task WhenTotalCountIsMissing_ThenPagingContinuesWhilePagesAreFull()
    {
        // Arrange
        using var connection = Fixtures.CreateConnection(Fixtures.CreateHandler());

        // Act
        var items = await connection.ReadAllPagesAsync<int>("clients", (offset, _, _) =>
        {
            IReadOnlyList<int> page = offset == 0 ? Enumerable.Range(0, 200).ToArray() : [200];
            return Task.FromResult<(IReadOnlyList<int>, long?, long?)?>((page, offset, null));
        }, CancellationToken.None);

        // Assert
        Assert.Equal(201, items.Count);
    }

    [Theory]
    [InlineData("192.168.1.1", "https://192.168.1.1")]
    [InlineData("console.local", "https://console.local")]
    [InlineData("::1", "https://[::1]")]
    [InlineData("[::1]", "https://[::1]")]
    [InlineData("[::1]:8443", "https://[::1]:8443")]
    public void WhenTheNetworkUrlIsCreated_ThenHostFormsAreNormalized(string host, string expectedOrigin)
    {
        // Act
        var networkUrl = UniFiConnection.CreateNetworkUrl(host);

        // Assert
        Assert.Equal($"{expectedOrigin}/proxy/network", networkUrl);
    }

    [Fact]
    public async Task WhenSitesAreReadWithASmallerPageCap_ThenTheNextOffsetIsSentOnTheWire()
    {
        // Arrange
        var handler = Fixtures.CreateHandler(maxPageSize: 1);
        using var connection = Fixtures.CreateConnection(handler);

        // Act
        var clients = await connection.ReadAllPagesAsync<ClientOverview>("clients", async (offset, limit, token) =>
        {
            var page = await connection.Api.V1.Sites[SiteId].Clients.GetAsync(configuration =>
            {
                configuration.QueryParameters.Offset = offset;
                configuration.QueryParameters.Limit = limit;
            }, token);
            return (page!.Data!, page.Offset, page.TotalCount);
        }, CancellationToken.None);

        // Assert
        Assert.True(clients.Count > 1);
        var queries = handler.Requests.Select(request => request.Query).ToList();
        Assert.Contains(queries, query => query.Contains("offset=1", StringComparison.Ordinal));
        Assert.Contains(queries, query => query.Contains("limit=200", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("fe80::1%2")]
    [InlineData("[fe80::1%2]:8443")]
    public void WhenTheHostHasAZoneId_ThenCreatingTheNetworkUrlThrows(string host)
    {
        // Act & Assert
        Assert.Throws<ArgumentException>(() => UniFiConnection.CreateNetworkUrl(host));
    }

    [Theory]
    [InlineData("key@evil.example")]
    [InlineData("console/x")]
    [InlineData("console/..")]
    [InlineData("console\\x")]
    [InlineData("console?x")]
    [InlineData("console#")]
    public void WhenTheHostHasUserInfoAPathAQueryOrAFragment_ThenCreatingTheNetworkUrlThrows(string host)
    {
        // Act & Assert
        var exception = Assert.Throws<ArgumentException>(() => UniFiConnection.CreateNetworkUrl(host));
        Assert.Contains("user info, a path, a query or a fragment", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenTheHostIsInvalid_ThenCreatingTheNetworkUrlThrowsWithTheParseFailureInside()
    {
        // Act & Assert
        var exception = Assert.Throws<ArgumentException>(() => UniFiConnection.CreateNetworkUrl("bad host name"));
        Assert.IsType<UriFormatException>(exception.InnerException);
    }
}
