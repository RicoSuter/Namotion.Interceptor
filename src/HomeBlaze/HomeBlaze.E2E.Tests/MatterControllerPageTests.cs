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
    private const string LightQrCode = "MT:Y.K90AFN00A90648G00";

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

    [Fact]
    public async Task WhenTheServerHasANode_ThenThePageListsItAndShowsItsRawValuesLive()
    {
        // Arrange
        await using var server = await StartServerAsync(MatterNodeBuilder.CreateLight().Build());
        var (name, controller) = await AddControllerAsync(server);
        try
        {
            var page = await OpenReadyPageAsync(name);

            // Act
            await page.GetByTestId("matter-node-row").Filter(new() { HasText = "Test Product" }).ClickAsync();
            var device = page.GetByTestId("matter-node-detail").GetByTestId("matter-device").First;
            await device.GetByTestId("matter-cluster").Filter(new() { HasText = "On/off" }).ClickAsync();
            var onOff = page.Locator("[data-testid='matter-raw-value'][data-name='OnOff'] td").Nth(1);
            await Assertions.Expect(onOff).ToHaveTextAsync("true");
            await server.SendEventAsync("attribute_updated", new JsonArray(7, "1/6/0", false));

            // Assert
            await Assertions.Expect(onOff).ToHaveTextAsync("false");
            await Assertions.Expect(device).ToContainTextAsync("MatterOnOffLight");
        }
        finally
        {
            _fixture.RemoveSubjectFromRoot(name, controller);
        }
    }

    [Fact]
    public async Task WhenWifiCredentialsAreSaved_ThenTheServerGetsThemAndThePageShowsThemSet()
    {
        // Arrange
        await using var server = await StartServerAsync();
        var (name, controller) = await AddControllerAsync(server);
        try
        {
            var page = await OpenReadyPageAsync(name);
            await Assertions.Expect(page.GetByTestId("matter-wifi-state")).ToHaveTextAsync("Not set");

            // Act
            await page.GetByTestId("matter-wifi-ssid").FillAsync("Home");
            await page.GetByTestId("matter-wifi-password").FillAsync("secret");
            await page.GetByTestId("matter-wifi-save").ClickAsync();
            var request = await server.ReadRequestAsync("set_wifi_credentials");
            var serverInfo = FakeMatterServer.CreateServerInfo(schemaVersion: 15, minSupportedSchemaVersion: 11);
            serverInfo["wifi_credentials_set"] = true;
            await server.SendEventAsync("server_info_updated", serverInfo);

            // Assert
            Assert.Equal("Home", request["args"]!["ssid"]!.GetValue<string>());
            Assert.Equal("secret", request["args"]!["credentials"]!.GetValue<string>());
            await Assertions.Expect(page.GetByTestId("matter-wifi-state")).ToHaveTextAsync("Set");
            await Assertions.Expect(page.GetByTestId("matter-wifi-result")).ToHaveTextAsync("The Matter server stored the Wi-Fi credentials.");
            await Assertions.Expect(page.GetByTestId("matter-wifi-password")).ToHaveValueAsync("");
        }
        finally
        {
            _fixture.RemoveSubjectFromRoot(name, controller);
        }
    }

    [Fact]
    public async Task WhenThreadDatasetIsNotHex_ThenItIsNotSent()
    {
        // Arrange
        await using var server = await StartServerAsync();
        var (name, controller) = await AddControllerAsync(server);
        try
        {
            var page = await OpenReadyPageAsync(name);

            // Act
            await page.GetByTestId("matter-thread-dataset").FillAsync("0e08zz");
            await page.GetByTestId("matter-thread-save").ClickAsync();

            // Assert
            await Assertions.Expect(page.GetByTestId("matter-thread-result")).ToContainTextAsync("must be hex digits");
            Assert.DoesNotContain(ReadRequests(server), request => request["command"]!.GetValue<string>() == "set_thread_dataset");
        }
        finally
        {
            _fixture.RemoveSubjectFromRoot(name, controller);
        }
    }

    [Fact]
    public async Task WhenACodeNeedsCredentialsThatAreMissing_ThenThePanelSaysSoAndDoesNotStart()
    {
        // Arrange
        await using var server = await StartServerAsync();
        server.ServerInfo!["thread_credentials_set"] = false;
        server.Handler = CreateHandler(request => request["command"]!.GetValue<string>() == "parse_onboarding_payload"
            ? CreateQrPayload(capabilities: 2)
            : null);
        var (name, controller) = await AddControllerAsync(server);
        try
        {
            var page = await OpenReadyPageAsync(name);

            // Act
            await StartAddingAsync(page, "MT:-24J042C00KA0648G00");

            // Assert
            await Assertions.Expect(page.GetByTestId("matter-add-result")).ToContainTextAsync("needs Wi-Fi credentials or a Thread dataset");
            await page.GetByTestId("matter-add-set-credentials").ClickAsync();
            await Assertions.Expect(page.GetByTestId("matter-wifi-ssid")).ToBeFocusedAsync();
            Assert.DoesNotContain(ReadRequests(server), request => request["command"]!.GetValue<string>() == "commission_with_code");
        }
        finally
        {
            _fixture.RemoveSubjectFromRoot(name, controller);
        }
    }

    [Fact]
    public async Task WhenCommissioningSucceeds_ThenTheNewNodeIsSelectedAndMarkedOnceItArrives()
    {
        // Arrange
        var node = new MatterNodeBuilder(9, "New Light").Build();
        await using var server = await StartServerAsync();
        server.Handler = CreateHandler(request => request["command"]!.GetValue<string>() switch
        {
            "parse_onboarding_payload" => CreateQrPayload(capabilities: 4),
            "commission_with_code" => node.DeepClone(),
            _ => null
        });
        var (name, controller) = await AddControllerAsync(server);
        try
        {
            var page = await OpenReadyPageAsync(name);

            // Act
            await StartAddingAsync(page, LightQrCode);
            await Assertions.Expect(page.GetByTestId("matter-add-result")).ToHaveTextAsync("The device was added.");
            await server.SendEventAsync("node_added", node.DeepClone());

            // Assert
            var row = page.GetByTestId("matter-node-row").Filter(new() { HasText = "New Light" });
            await Assertions.Expect(row.GetByTestId("matter-node-new")).ToBeVisibleAsync();
            await Assertions.Expect(page.GetByTestId("matter-node-detail")).ToContainTextAsync("Node 9");
            Assert.True((await server.ReadRequestAsync("commission_with_code"))["args"]!["network_only"]!.GetValue<bool>());
        }
        finally
        {
            _fixture.RemoveSubjectFromRoot(name, controller);
        }
    }

    [Fact]
    public async Task WhenCommissioningFails_ThenThePanelShowsTheReasonInPlainWords()
    {
        // Arrange
        await using var server = await StartServerAsync();
        server.Handler = CreateHandler(request => request["command"]!.GetValue<string>() switch
        {
            "parse_onboarding_payload" => CreateQrPayload(capabilities: 4),
            "commission_with_code" => throw new FakeMatterServerErrorException(new JsonObject
            {
                ["error_code"] = 1, ["details"] = "Discovery timed out", ["reason"] = "not-discovered"
            }),
            _ => null
        });
        var (name, controller) = await AddControllerAsync(server);
        try
        {
            var page = await OpenReadyPageAsync(name);

            // Act
            await StartAddingAsync(page, LightQrCode);

            // Assert
            await Assertions.Expect(page.GetByTestId("matter-add-result")).ToHaveTextAsync("No device found. Is it in pairing mode and on the same network?");
        }
        finally
        {
            _fixture.RemoveSubjectFromRoot(name, controller);
        }
    }

    [Fact]
    public async Task WhenCommissioningIsCanceled_ThenThePanelSaysTheDeviceCanStillAppear()
    {
        // Arrange
        await using var server = await StartServerAsync();
        server.LeaveUnansweredRequestsOpen = true;
        server.Handler = CreateHandler(request => request["command"]!.GetValue<string>() == "parse_onboarding_payload"
            ? CreateQrPayload(capabilities: 4)
            : null);
        var (name, controller) = await AddControllerAsync(server);
        try
        {
            var page = await OpenReadyPageAsync(name);
            await StartAddingAsync(page, LightQrCode);
            await server.ReadRequestAsync("commission_with_code");

            // Act
            await page.GetByTestId("matter-add-cancel").ClickAsync();

            // Assert
            await Assertions.Expect(page.GetByTestId("matter-add-result")).ToContainTextAsync("the device can still appear in the list");
            await Assertions.Expect(page.GetByTestId("matter-add-progress")).ToHaveCountAsync(0);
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

    private static JsonObject CreateQrPayload(int capabilities) => new()
    {
        ["type"] = "qr",
        ["payloads"] = new JsonArray(new JsonObject
        {
            ["setup_pin_code"] = 20202021, ["discriminator"] = 3840, ["vendor_id"] = 0xFFF1, ["product_id"] = 0x8000, ["discovery_capabilities"] = capabilities
        })
    };

    private static List<JsonObject> ReadRequests(FakeMatterServer server)
    {
        var requests = new List<JsonObject>();
        while (server.Requests.Reader.TryRead(out var request))
        {
            requests.Add(request);
        }

        return requests;
    }

    private async Task<(string Name, MatterController Controller)> AddControllerAsync(FakeMatterServer server)
    {
        var (name, controller) = await _fixture.AddSubjectToRootAsync<MatterController>(controller => controller.ServerUrl = server.Url.ToString());
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Status == HomeBlaze.Abstractions.ServiceStatus.Running, () => controller.StatusMessage);
        return (name, controller);
    }

    // The page acts once its circuit runs and the controller shows itself connected, which enables the panel's buttons.
    private async Task<IPage> OpenReadyPageAsync(string name)
    {
        var page = await _fixture.OpenSubjectPageAsync(name);
        await Assertions.Expect(page.GetByTestId("matter-page").GetByTestId("matter-connection").First).ToHaveTextAsync("Connected");
        return page;
    }

    private static async Task StartAddingAsync(IPage page, string code)
    {
        await page.GetByTestId("matter-add-code").FillAsync(code);
        var start = page.GetByTestId("matter-add-start");
        await Assertions.Expect(start).ToBeEnabledAsync();
        await start.ClickAsync();
    }
}
