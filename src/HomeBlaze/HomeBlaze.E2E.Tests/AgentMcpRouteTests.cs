using System.Net;
using System.Net.Http.Headers;
using System.Text;
using HomeBlaze.AI.Agents;
using HomeBlaze.E2E.Tests.Infrastructure;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace HomeBlaze.E2E.Tests;

[Collection(nameof(PlaywrightCollection))]
[Trait("Category", "Integration")]
public class AgentMcpRouteTests
{
    private readonly PlaywrightFixture _fixture;

    public AgentMcpRouteTests(PlaywrightFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task WhenTheAgentRouteIsRequested_ThenOnlyTheLoopbackListenerServesIt()
    {
        // Arrange
        var agentEndpoint = _fixture.ServerServices.GetRequiredService<IAgentEndpointAddress>().GetAgentEndpoint();
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
        var mainServerUrl = new Uri(new Uri(_fixture.ServerAddress), agentEndpoint!.AbsolutePath);
        var adminPage = await _fixture.CreatePageAsync(SignedInAs.Admin);
        var administration = _fixture.CreateAdministration();
        var created = await administration.CreateMcpKeyAsync(CancellationToken.None);
        Assert.True(created.Succeeded, created.Error);

        try
        {
            // Act
            using var mainServerResponse = await client.PostAsync(
                mainServerUrl, new StringContent("{}", Encoding.UTF8, "application/json"));
            // With the cookies of the signed in administrator and the key of /mcp, which covers the paths below it, so that
            // only a route the main server does not serve is left to answer.
            var adminResponse = await adminPage.APIRequest.PostAsync(mainServerUrl.ToString(), new()
            {
                Data = "{}",
                Headers = new Dictionary<string, string>
                {
                    ["Content-Type"] = "application/json",
                    ["Authorization"] = "Bearer " + created.McpKey
                },
                MaxRedirects = 0
            });
            using var listenerRequest = new HttpRequestMessage(HttpMethod.Post, agentEndpoint);
            listenerRequest.Content = new StringContent("{}", Encoding.UTF8, "application/json");
            listenerRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", created.McpKey);
            using var listenerResponse = await client.SendAsync(listenerRequest);

            // Assert
            // Without the key, any request below /mcp gets 401, served route or not. With it, 404 shows that no route answers,
            // and the routes of the main server that it has none, as one that allows no anonymous access would give 404 too.
            Assert.Equal(HttpStatusCode.Unauthorized, mainServerResponse.StatusCode);
            Assert.Equal((int)HttpStatusCode.NotFound, adminResponse.Status);
            Assert.DoesNotContain(
                _fixture.ServerServices.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>(),
                endpoint => $"/{endpoint.RoutePattern.RawText?.TrimStart('/')}".StartsWith(agentEndpoint.AbsolutePath, StringComparison.OrdinalIgnoreCase));
            // The listener takes only the token of a running turn, not the key of /mcp.
            Assert.Equal(HttpStatusCode.Unauthorized, listenerResponse.StatusCode);
            Assert.Equal("127.0.0.1", agentEndpoint.Host);
            Assert.NotEqual(new Uri(_fixture.ServerAddress).Port, agentEndpoint.Port);
        }
        finally
        {
            await administration.RevokeMcpKeyAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task WhenTheKeyOfTheMcpUserIsCreatedAndRevoked_ThenTheMcpServerAnswersOnlyInBetweenAndWithTheKey()
    {
        // Arrange
        using var client = new HttpClient();
        var administration = _fixture.CreateAdministration();
        var closed = await ListToolsAsync(client, key: null);

        // Act
        var created = await administration.CreateMcpKeyAsync(CancellationToken.None);
        (HttpStatusCode Status, string Body) withKey;
        (HttpStatusCode Status, string Body) withoutKey;
        try
        {
            withKey = await ListToolsAsync(client, created.McpKey);
            withoutKey = await ListToolsAsync(client, key: null);
        }
        finally
        {
            await administration.RevokeMcpKeyAsync(CancellationToken.None);
        }

        var revoked = await ListToolsAsync(client, created.McpKey);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, closed.Status);
        Assert.Contains("\"Create Key\" on the user \"mcp\"", closed.Body, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, withKey.Status);
        Assert.Contains("\"browse\"", withKey.Body, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Unauthorized, withoutKey.Status);
        Assert.Equal(closed, revoked);
    }

    [Fact]
    public async Task WhenTheMcpServerIsRequestedWithAnotherMethodContentTypeOrPath_ThenItRefusesWithoutARedirect()
    {
        // Arrange
        // Follows no redirect, and accepts no JSON, as the app answers a request that accepts it without a redirect.
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Accept.ParseAdd("text/event-stream");
        (HttpMethod Method, string Path, string? ContentType, string WithKey)[] requests =
        [
            (HttpMethod.Get, "/mcp", null, "405 POST"),
            (HttpMethod.Head, "/mcp", null, "405 POST"),
            (HttpMethod.Delete, "/mcp", null, "405 POST"),
            (HttpMethod.Options, "/mcp", null, "405 POST"),
            (HttpMethod.Post, "/mcp", "text/plain", "415 "),
            (HttpMethod.Get, "/mcp/other", null, "404 "),
            (HttpMethod.Post, "/mcp/other", "application/json", "404 "),
            // In Development, the static assets handle every path that ends with a file name.
            (HttpMethod.Get, "/mcp/other.js", null, "404 ")
        ];
        var administration = _fixture.CreateAdministration();
        var created = await administration.CreateMcpKeyAsync(CancellationToken.None);
        Assert.True(created.Succeeded, created.Error);
        var withKey = new List<string>();
        var withoutKey = new List<string>();
        var withOrigin = new List<string>();
        string otherPath;

        // Act
        try
        {
            foreach (var (method, path, contentType, _) in requests)
            {
                withKey.Add(await SendAsync(client, method, path, contentType, created.McpKey));
                withoutKey.Add(await SendAsync(client, method, path, contentType, key: null));
                withOrigin.Add(await SendAsync(client, method, path, contentType, created.McpKey, "https://example.com"));
            }

            otherPath = await SendAsync(client, HttpMethod.Get, "/mcpx", contentType: null, created.McpKey);
        }
        finally
        {
            await administration.RevokeMcpKeyAsync(CancellationToken.None);
        }

        // Assert
        Assert.Equal(requests.Select(request => request.WithKey), withKey);
        Assert.All(withoutKey, answer => Assert.Equal("401 ", answer));
        Assert.All(withOrigin, answer => Assert.Equal("403 ", answer));
        Assert.Equal("302 ", otherPath);
    }

    // Returns the status and the allowed methods of the answer. With an origin, OPTIONS is sent as a preflight.
    private async Task<string> SendAsync(
        HttpClient client, HttpMethod method, string path, string? contentType, string? key, string? origin = null)
    {
        using var request = new HttpRequestMessage(method, new Uri(new Uri(_fixture.ServerAddress), path));
        if (contentType is not null)
        {
            request.Content = new StringContent("{}", Encoding.UTF8, contentType);
        }

        if (key is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        }

        if (origin is not null)
        {
            request.Headers.Add("Origin", origin);
            request.Headers.Add("Access-Control-Request-Method", "POST");
        }

        using var response = await client.SendAsync(request);
        return $"{(int)response.StatusCode} {string.Join(", ", response.Content.Headers.Allow)}";
    }

    private async Task<(HttpStatusCode Status, string Body)> ListToolsAsync(HttpClient client, string? key)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(new Uri(_fixture.ServerAddress), "/mcp"));
        request.Content = new StringContent("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""", Encoding.UTF8, "application/json");
        request.Headers.Accept.ParseAdd("application/json, text/event-stream");
        if (key is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        }

        using var response = await client.SendAsync(request);
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }
}
