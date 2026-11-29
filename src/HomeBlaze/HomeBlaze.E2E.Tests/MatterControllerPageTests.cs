using System.Text.Json.Nodes;
using HomeBlaze.E2E.Tests.Infrastructure;
using Microsoft.Playwright;
using Namotion.Devices.Matter;
using Namotion.Devices.Matter.Tests;
using Namotion.Interceptor.Testing;
using Namotion.Matter.Tests.Server;

namespace HomeBlaze.E2E.Tests;

/// <summary>The Matter page against the fake matterjs-server of the protocol tests, which the real client talks to.</summary>
[Collection(nameof(PlaywrightCollection))]
[Trait("Category", "Integration")]
public class MatterControllerPageTests
{
    private readonly PlaywrightFixture _fixture;

    public MatterControllerPageTests(PlaywrightFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task WhenTheWidgetIsOnAPage_ThenItShowsTheServerAndTheDashboardLink()
    {
        // Arrange
        await using var server = await StartServerAsync(MatterNodeBuilder.CreateLight().Build());
        var (name, controller) = await AddControllerAsync(server);
        try
        {
            await _fixture.WriteDemoPageAsync("Scratch.md", $"---\ntitle: Scratch\n---\n\n# Scratch\n\n:: HomeBlaze.Components.Widget Path=\"/{name}\"\n::\n");
            var page = await _fixture.CreatePageAsync();

            // Act
            await page.GotoAsync($"{_fixture.ServerAddress}pages/Demo/Scratch.md");

            // Assert
            var widget = page.GetByTestId("matter-controller-widget");
            await Assertions.Expect(widget.GetByTestId("matter-widget-node-count")).ToHaveTextAsync("1");
            await Assertions.Expect(widget.GetByTestId("matter-widget-server-version")).ToHaveTextAsync("fake/1.0");
            await Assertions.Expect(widget.GetByTestId("matter-widget-dashboard-link"))
                .ToHaveAttributeAsync("href", $"http://{server.Url.Authority}/");
        }
        finally
        {
            _fixture.RemoveSubjectFromRoot(name, controller);
        }
    }

    private static async Task<FakeMatterServer> StartServerAsync(params JsonObject[] nodes)
    {
        var server = await FakeMatterServer.StartAsync();
        server.ServerInfo!["bluetooth_enabled"] = true;
        server.ServerInfo["wifi_credentials_set"] = false;
        server.Handler = CreateHandler(_ => null, nodes);
        return server;
    }

    // Answers start_listening with the nodes and every other request through the handler.
    private static Func<JsonObject, JsonNode?> CreateHandler(Func<JsonObject, JsonNode?> handler, JsonObject[]? nodes = null)
    {
        var snapshot = new JsonArray((nodes ?? []).Select(node => (JsonNode)node.DeepClone()).ToArray());
        return request => request["command"]!.GetValue<string>() == "start_listening" ? snapshot.DeepClone() : handler(request);
    }

    private async Task<(string Name, MatterController Controller)> AddControllerAsync(FakeMatterServer server)
    {
        var (name, controller) = await _fixture.AddSubjectToRootAsync<MatterController>(controller => controller.ServerUrl = server.Url.ToString());
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Status == HomeBlaze.Abstractions.ServiceStatus.Running, () => controller.StatusMessage);
        return (name, controller);
    }
}
