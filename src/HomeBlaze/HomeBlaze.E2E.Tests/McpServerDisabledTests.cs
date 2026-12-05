using System.Net;
using HomeBlaze.Authentication;
using HomeBlaze.Components;
using HomeBlaze.E2E.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Namotion.Interceptor.Testing;

namespace HomeBlaze.E2E.Tests;

/// <summary>
/// Starts the application without the external MCP server, as outside of Development by default. The shared server of the
/// other tests runs with it.
/// </summary>
[Collection(nameof(PlaywrightCollection))]
[Trait("Category", "Integration")]
public sealed class McpServerDisabledTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("homeblaze-e2e-mcp-disabled-");

    [Fact]
    public async Task WhenTheMcpServerIsDisabled_ThenTheAppAnswersWithoutTheKeyOfTheMcpEndpoint()
    {
        // Arrange
        // A root of its own, as every path of the application's data derives from it.
        var files = Directory.CreateDirectory(Path.Combine(_directory.FullName, "Files"));
        var rootPath = Path.Combine(_directory.FullName, "Root.json");
        await File.WriteAllTextAsync(rootPath, $$"""
            {
              "$type": "HomeBlaze.Storage.FluentStorageContainer",
              "storageType": "disk",
              "connectionString": {{System.Text.Json.JsonSerializer.Serialize(files.FullName)}},
              "enableFileWatching": false
            }
            """);
        await using var factory = new WebTestingHostFactory<App>(
            [],
            Path.Combine(_directory.FullName, "authentication.db"),
            new Dictionary<string, string>
            {
                ["McpServer:Enabled"] = "false",
                ["HomeBlaze:RootConfigFile"] = rootPath
            });
        var address = new Uri(factory.ServerAddress);
        var database = factory.Services.GetRequiredService<AuthenticationDatabase>();
        await AsyncTestHelpers.WaitUntilAsync(() => database.IsReady);
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });

        // Act
        using var app = await client.GetAsync(address);
        using var mcp = await client.PostAsync(new Uri(address, "/mcp"), new StringContent("{}"));

        // Assert
        Assert.Equal(HttpStatusCode.OK, app.StatusCode);
        // No endpoint is left at /mcp, so the fallback policy sends the request to sign in, as for any unknown path.
        Assert.Equal(HttpStatusCode.Redirect, mcp.StatusCode);
        Assert.Empty(mcp.Headers.WwwAuthenticate);
    }

    public void Dispose()
    {
        try
        {
            _directory.Delete(recursive: true);
        }
        catch (IOException)
        {
            // A file that the stopped server still holds open stays in the temporary directory.
        }
    }
}
