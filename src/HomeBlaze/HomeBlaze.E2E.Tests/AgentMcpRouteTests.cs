using System.Net;
using System.Net.Http.Headers;
using System.Text;
using HomeBlaze.AI.Agents;
using HomeBlaze.E2E.Tests.Infrastructure;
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
        // Without following redirects, so that a challenge of the main server is seen as such.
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
            // The fallback policy sends any request that is not signed in to sign in, served route or not, so this only shows the
            // request is unauthenticated. The signed in administrator is not redirected, and the main server has no agent route to answer.
            Assert.Equal(HttpStatusCode.Redirect, mainServerResponse.StatusCode);
            Assert.Equal("/", new Uri(new Uri(_fixture.ServerAddress), mainServerResponse.Headers.Location!).AbsolutePath);
            Assert.NotEqual((int)HttpStatusCode.Redirect, adminResponse.Status);
            Assert.Contains(adminResponse.Status, new[] { 404, 405 });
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
