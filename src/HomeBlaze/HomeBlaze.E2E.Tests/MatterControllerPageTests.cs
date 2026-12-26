using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using HomeBlaze.E2E.Tests.Infrastructure;
using Microsoft.Playwright;
using Namotion.Devices.Matter;
using Namotion.Interceptor.Testing;
using Namotion.Matter.Server;
using Namotion.Matter.Testing;

namespace HomeBlaze.E2E.Tests;

/// <summary>The Matter page against the fake matterjs-server of the protocol tests, which the real client talks to.</summary>
[Collection(nameof(PlaywrightCollection))]
[Trait("Category", "Integration")]
public class MatterControllerPageTests
{
    private const string LightQrCode = "MT:Y.K90AFN00A90648G00";

    private static readonly Regex SuccessColor = new(@"\bmud-success-text\b");

    private readonly PlaywrightFixture _fixture;

    public MatterControllerPageTests(PlaywrightFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task WhenTheWidgetIsOnAPage_ThenItShowsTheServerAndTheDashboardLink()
    {
        // Arrange
        await using var server = await StartServerAsync([], MatterNodeBuilder.CreateLight().Build());
        var (name, controller) = await AddControllerAsync(server);
        try
        {
            // Act
            var page = await OpenWidgetPageAsync(name);

            // Assert
            var widget = page.GetByTestId("matter-controller-widget");
            await Assertions.Expect(widget.GetByTestId("matter-widget-node-count")).ToHaveTextAsync("1");
            await Assertions.Expect(widget.GetByTestId("matter-server-version")).ToHaveTextAsync("fake/1.0");
            await Assertions.Expect(widget.GetByTestId("matter-dashboard-link"))
                .ToHaveAttributeAsync("href", $"http://{server.Url.Authority}/?url={Uri.EscapeDataString(server.Url.AbsoluteUri)}");
            await Assertions.Expect(widget.GetByTestId("matter-widget-icon")).ToHaveClassAsync(SuccessColor);
        }
        finally
        {
            _fixture.RemoveSubjectFromRoot(name, controller);
        }
    }

    [Fact]
    public async Task WhenTheConnectionIsLost_ThenTheWidgetShowsWhyAndNoDashboardLink()
    {
        // Arrange
        await using var server = await StartServerAsync([]);
        var (name, controller) = await AddControllerAsync(server);
        try
        {
            var page = await OpenWidgetPageAsync(name);
            var widget = page.GetByTestId("matter-controller-widget");
            await Assertions.Expect(widget.GetByTestId("matter-dashboard-link")).ToBeVisibleAsync();

            // Act
            server.CloseClient();
            await AsyncTestHelpers.WaitUntilAsync(() => controller.Status == HomeBlaze.Abstractions.ServiceStatus.Error);

            // Assert
            await Assertions.Expect(widget.GetByTestId("matter-status-message")).ToHaveTextAsync("The Matter server closed the connection.");
            await Assertions.Expect(widget.GetByTestId("matter-dashboard-link")).ToHaveCountAsync(0);
            await Assertions.Expect(widget.GetByTestId("matter-widget-icon")).Not.ToHaveClassAsync(SuccessColor);
        }
        finally
        {
            _fixture.RemoveSubjectFromRoot(name, controller);
        }
    }

    [Fact]
    public async Task WhenTheServerHasANode_ThenThePageLinksItsDeviceToTheSubjectBrowserWhichShowsTheValuesLive()
    {
        // Arrange
        await using var server = await StartServerAsync([], MatterNodeBuilder.CreateLight().Build());
        var (name, controller) = await AddControllerAsync(server);
        try
        {
            var page = await OpenReadyPageAsync(name);
            await page.GetByTestId("matter-node-name").Filter(new() { HasText = "Test Product" }).ClickAsync();
            await Assertions.Expect(page.GetByTestId("matter-node-open")).ToHaveAttributeAsync("href", $"/browser/{name}/Nodes/7");
            var device = page.GetByTestId("matter-node-detail").GetByTestId("matter-device").First;
            await Assertions.Expect(device).ToContainTextAsync("MatterOnOffLight");

            // Act
            await device.Locator(":scope > [data-testid='matter-device-header']").GetByTestId("matter-device-open").ClickAsync();
            await _fixture.WaitForUrlAsync(page, url => url.EndsWith($"/browser/{name}/Nodes/7/Devices/1", StringComparison.Ordinal));
            await page.WaitForFunctionAsync(SubjectBrowserPage.IsInteractive);
            await LastPane(page).Locator(".subject-pane-child-name").GetByText("On/off", new() { Exact = true }).ClickAsync();
            await _fixture.WaitForUrlAsync(page, url => url.EndsWith("/Devices/1/Clusters/6", StringComparison.Ordinal));
            var onOff = GetPaneValue(page, "OnOff").GetByTestId("subject-pane-value-text");
            await Assertions.Expect(onOff).ToHaveTextAsync("Yes");
            await server.SendEventAsync("attribute_updated", new JsonArray(7, "1/6/0", false));

            // Assert
            await Assertions.Expect(onOff).ToHaveTextAsync("No");
        }
        finally
        {
            _fixture.RemoveSubjectFromRoot(name, controller);
        }
    }

    [Fact]
    public async Task WhenThePageIsPhoneWide_ThenTheNodeTableFitsWithoutScrolling()
    {
        // Arrange
        await using var server = await StartServerAsync([], MatterNodeBuilder.CreateLight().Build());
        var (name, controller) = await AddControllerAsync(server);
        try
        {
            var page = await OpenReadyPageAsync(name, new() { Width = 390, Height = 844 });

            // Act
            await page.GetByTestId("matter-node-name").ClickAsync();

            // Assert
            await Assertions.Expect(page.GetByTestId("matter-node-detail")).ToBeVisibleAsync();
            Assert.True(await FitsWithoutScrollingAsync(page.GetByTestId("matter-node-table")), "The node table scrolls.");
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
        await using var server = await StartServerAsync([]);
        var (name, controller) = await AddControllerAsync(server);
        try
        {
            var page = await OpenReadyPageAsync(name);
            await Assertions.Expect(page.GetByTestId("matter-capability-wifi")).ToHaveTextAsync("Wi-Fi credentials: not set");

            // Act
            await page.GetByTestId("matter-wifi-ssid").FillAsync("Home");
            await page.GetByTestId("matter-wifi-password").FillAsync("secret");
            await page.GetByTestId("matter-wifi-save").ClickAsync();
            var request = await server.ReadRequestAsync("set_wifi_credentials");
            var serverInfo = server.ServerInfo!.DeepClone().AsObject();
            serverInfo["wifi_credentials_set"] = true;
            await server.SendEventAsync("server_info_updated", serverInfo);

            // Assert
            Assert.Equal("Home", request["args"]!["ssid"]!.GetValue<string>());
            Assert.Equal("secret", request["args"]!["credentials"]!.GetValue<string>());
            await Assertions.Expect(page.GetByTestId("matter-capability-wifi")).ToHaveTextAsync("Wi-Fi credentials: set");
            await Assertions.Expect(page.GetByTestId("matter-wifi-result")).ToHaveTextAsync("The Matter server stored the Wi-Fi credentials.");
            await Assertions.Expect(page.GetByTestId("matter-wifi-password")).ToHaveValueAsync("");
        }
        finally
        {
            _fixture.RemoveSubjectFromRoot(name, controller);
        }
    }

    [Fact]
    public async Task WhenAThreadDatasetIsPastedAsOtCtlPrintsIt_ThenTheServerGetsTheHexAndTheFieldClears()
    {
        // Arrange
        await using var server = await StartServerAsync([]);
        var (name, controller) = await AddControllerAsync(server);
        try
        {
            var page = await OpenReadyPageAsync(name);

            // Act: the field is single line, so the browser drops the line breaks and keeps the spaces
            await page.GetByTestId("matter-thread-dataset").FillAsync("0e08 0000 0000\n0001 0000\nDone\n");
            await page.GetByTestId("matter-thread-save").ClickAsync();
            var request = await server.ReadRequestAsync("set_thread_dataset");

            // Assert
            Assert.Equal("0e080000000000010000", request["args"]!["dataset"]!.GetValue<string>());
            await Assertions.Expect(page.GetByTestId("matter-thread-result")).ToHaveTextAsync("The Matter server stored the Thread dataset.");
            await Assertions.Expect(page.GetByTestId("matter-thread-dataset")).ToHaveValueAsync("");
        }
        finally
        {
            _fixture.RemoveSubjectFromRoot(name, controller);
        }
    }

    [Fact]
    public async Task WhenABorderRouterIsConfigured_ThenThePageShowsItInsteadOfTheDatasetField()
    {
        // Arrange
        await using var router = await FakeThreadBorderRouter.StartAsync();
        await using var server = await StartServerAsync(new()
        {
            ["get_all_credentials"] = () => new JsonObject
            {
                ["wifi"] = new JsonArray(), ["thread"] = new JsonArray(new JsonObject { ["id"] = "default" })
            }
        });
        server.ServerInfo!["thread_credentials_set"] = false;
        var (name, controller) = await AddControllerAsync(server, router.Url);
        try
        {
            // Act
            var page = await OpenReadyPageAsync(name);
            var request = await server.ReadRequestAsync("set_thread_dataset");

            // Assert
            Assert.Equal(router.Dataset, request["args"]!["dataset"]!.GetValue<string>());
            var entryId = request["args"]!["id"]!.GetValue<string>();
            Assert.Matches("^homeblaze-thread-[0-9a-f]{16}$", entryId);
            await Assertions.Expect(page.GetByTestId("matter-border-router-state")).ToHaveTextAsync("reachable");
            await Assertions.Expect(page.GetByTestId("matter-border-router-thread")).ToHaveTextAsync("on (leader)");
            await Assertions.Expect(page.GetByTestId("matter-border-router-network")).ToHaveTextAsync(new Regex("^HomeBlaze-[0-9A-F]{4}$"));
            await Assertions.Expect(page.GetByTestId("matter-border-router-firmware")).ToHaveTextAsync(router.Firmware);
            await Assertions.Expect(page.GetByTestId("matter-capability-border-router")).ToHaveTextAsync("Thread border router: connected");
            await Assertions.Expect(page.GetByTestId("matter-capability-thread")).ToHaveTextAsync("Thread network: passed to the Matter server");
            await Assertions.Expect(page.GetByTestId("matter-thread-dataset")).ToHaveCountAsync(0);
            Assert.DoesNotContain(router.Dataset![^32..], await page.ContentAsync(), StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            _fixture.RemoveSubjectFromRoot(name, controller);
        }
    }

    [Fact]
    public async Task WhenTheComposeBorderRouterIsChosenInTheSettings_ThenItsSocketIsSaved()
    {
        // Arrange
        await using var stored = await _fixture.AddStoredSubjectAsync<MatterController>(_ => { });
        var page = await SubjectBrowserPage.OpenAsync(_fixture, stored.Name);
        var editButton = page.Locator("#scrollContainer [data-testid='edit-subject-button']").Last;
        await Assertions.Expect(editButton).ToBeVisibleAsync();
        await editButton.ClickAsync();
        var dialog = page.GetByRole(AriaRole.Dialog);
        // The form shows the controller's server URL once it handles input.
        await Assertions.Expect(dialog.GetByTestId("matter-edit-server-url")).ToHaveValueAsync(MatterController.DefaultServerUrl);
        var url = dialog.GetByTestId("matter-edit-thread-border-router-url");

        // Act
        await dialog.GetByTestId("matter-edit-thread-border-router-compose").ClickAsync();
        await Assertions.Expect(url).ToHaveValueAsync(MatterController.ComposeThreadBorderRouterUrl);
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
        await Assertions.Expect(dialog).ToHaveCountAsync(0);

        // Assert
        Assert.Equal(MatterController.ComposeThreadBorderRouterUrl, stored.Subject.ThreadBorderRouterUrl);
    }

    [Fact]
    public async Task WhenTheBorderRouterIsUnreachable_ThenThePageShowsWhatToCheck()
    {
        // Arrange
        await using var server = await StartServerAsync([]);
        var missingSocket = UnixSocketUrl.FromPath(Path.Combine(Path.GetTempPath(), $"nobr-{Guid.NewGuid():N}"[..13] + ".sock"));
        var (name, controller) = await AddControllerAsync(server, missingSocket.ToString());
        try
        {
            // Act
            var page = await OpenReadyPageAsync(name);

            // Assert
            await Assertions.Expect(page.GetByTestId("matter-border-router-problem"))
                .ToContainTextAsync("that the stick has Thread firmware (OpenThread RCP), which HomeBlaze cannot check itself");
            await Assertions.Expect(page.GetByTestId("matter-capability-border-router")).ToHaveTextAsync("Thread border router: not available");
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
        await using var server = await StartServerAsync(new() { ["parse_onboarding_payload"] = () => CreateQrPayload(capabilities: 2) });
        server.ServerInfo!["thread_credentials_set"] = false;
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
            while (server.Requests.Reader.TryRead(out var request))
            {
                Assert.NotEqual("commission_with_code", request["command"]!.GetValue<string>());
            }
        }
        finally
        {
            _fixture.RemoveSubjectFromRoot(name, controller);
        }
    }

    [Fact]
    public async Task WhenACodeNamesNoWayToFindTheDevice_ThenThePanelSearchesOnTheNetworkWithoutOfferingCredentials()
    {
        // Arrange: the Matter server decodes this code with discovery capabilities 0
        await using var server = await StartServerAsync(new() { ["parse_onboarding_payload"] = () => CreateQrPayload(capabilities: 0) });
        server.LeaveUnansweredRequestsOpen = true;
        var (name, controller) = await AddControllerAsync(server);
        try
        {
            var page = await OpenReadyPageAsync(name);

            // Act
            await StartAddingAsync(page, "MT:Y.K900C415FRI436C00");

            // Assert
            var request = await server.ReadRequestAsync("commission_with_code");
            Assert.True(request["args"]!["network_only"]!.GetValue<bool>());
            await Assertions.Expect(page.GetByTestId("matter-add-summary")).ToContainTextAsync(
                "The code does not say how the device can be found. The Matter server searches it on the network.");
            await Assertions.Expect(page.GetByTestId("matter-add-progress")).ToBeVisibleAsync();
            await Assertions.Expect(page.GetByTestId("matter-add-set-credentials")).ToHaveCountAsync(0);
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
        await using var server = await StartServerAsync(new()
        {
            ["parse_onboarding_payload"] = () => CreateQrPayload(capabilities: 4),
            ["commission_with_code"] = () => node.DeepClone()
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
            var row = page.GetByTestId("matter-node-name").Filter(new() { HasText = "New Light" });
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
        await using var server = await StartServerAsync(new()
        {
            ["parse_onboarding_payload"] = () => CreateQrPayload(capabilities: 4),
            ["commission_with_code"] = () => throw new FakeMatterServerErrorException(new JsonObject
            {
                ["error_code"] = 1, ["details"] = "Discovery timed out", ["reason"] = "not-discovered"
            })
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
        await using var server = await StartServerAsync(new() { ["parse_onboarding_payload"] = () => CreateQrPayload(capabilities: 4) });
        server.LeaveUnansweredRequestsOpen = true;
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

    [Fact]
    public async Task WhenANewAttemptFailsWhileTheCanceledOneStillRuns_ThenThePanelSaysThePreviousIsStillRunning()
    {
        // Arrange: the server leaves the first commissioning open and fails the next one
        var attempts = 0;
        await using var server = await StartServerAsync(new()
        {
            ["parse_onboarding_payload"] = () => CreateQrPayload(capabilities: 4),
            ["commission_with_code"] = () => Interlocked.Increment(ref attempts) == 1
                ? null
                : throw new FakeMatterServerErrorException(new JsonObject { ["error_code"] = 1, ["details"] = "Discovery timed out", ["reason"] = "not-discovered" })
        });
        server.LeaveUnansweredRequestsOpen = true;
        var (name, controller) = await AddControllerAsync(server);
        try
        {
            var page = await OpenReadyPageAsync(name);
            await StartAddingAsync(page, LightQrCode);
            await server.ReadRequestAsync("commission_with_code");
            await page.GetByTestId("matter-add-cancel").ClickAsync();
            await Assertions.Expect(page.GetByTestId("matter-add-result")).ToContainTextAsync("the device can still appear in the list");

            // Act
            await StartAddingAsync(page, LightQrCode);

            // Assert
            await Assertions.Expect(page.GetByTestId("matter-add-result")).ToHaveTextAsync("The previous commissioning is still running.");
        }
        finally
        {
            _fixture.RemoveSubjectFromRoot(name, controller);
        }
    }

    [Fact]
    public async Task WhenANodeIsRemovedAfterConfirmation_ThenTheServerRemovesItAndTheListUpdates()
    {
        // Arrange
        await using var server = await StartServerAsync([], MatterNodeBuilder.CreateLight().Build());
        var (name, controller) = await AddControllerAsync(server);
        try
        {
            var page = await OpenReadyPageAsync(name);
            await page.GetByTestId("matter-node-name").Filter(new() { HasText = "Test Product" }).ClickAsync();

            // Act
            await page.GetByTestId("matter-node-remove").ClickAsync();
            var dialog = page.GetByRole(AriaRole.Dialog);
            await Assertions.Expect(dialog).ToContainTextAsync("Remove 'Test Product' from Matter?");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Remove", Exact = true }).ClickAsync();
            var request = await server.ReadRequestAsync("remove_node");
            await server.SendEventAsync("node_removed", 7);

            // Assert
            Assert.Equal(7, request["args"]!["node_id"]!.GetValue<int>());
            await Assertions.Expect(page.GetByTestId("matter-node-name")).ToHaveCountAsync(0);
            await Assertions.Expect(page.GetByTestId("matter-node-detail")).ToHaveCountAsync(0);
            await Assertions.Expect(page.GetByTestId("matter-nodes-empty")).ToBeVisibleAsync();
        }
        finally
        {
            _fixture.RemoveSubjectFromRoot(name, controller);
        }
    }

    // Answers start_listening with the nodes and every other request with the handler of its command.
    private static async Task<FakeMatterServer> StartServerAsync(Dictionary<string, Func<JsonNode?>> handlers, params JsonObject[] nodes)
    {
        var server = await FakeMatterServer.StartAsync();
        server.ServerInfo!["bluetooth_enabled"] = true;
        server.ServerInfo["wifi_credentials_set"] = false;
        var snapshot = new JsonArray(nodes.Select(node => (JsonNode)node.DeepClone()).ToArray());
        handlers["start_listening"] = () => snapshot.DeepClone();
        server.Handler = request => handlers.GetValueOrDefault(request["command"]!.GetValue<string>())?.Invoke();
        return server;
    }

    private static ILocator LastPane(IPage page) => page.Locator("#scrollContainer [data-testid='subject-pane']").Last;

    // A value row of the last pane of the subject browser.
    private static ILocator GetPaneValue(IPage page, string name)
        => LastPane(page)
            .GetByTestId("subject-pane-value")
            .Filter(new() { Has = page.GetByTestId("subject-pane-value-name").GetByText(name, new() { Exact = true }) });

    private static Task<bool> FitsWithoutScrollingAsync(ILocator element)
        => element.Locator(".mud-table-container").EvaluateAsync<bool>("container => container.scrollWidth <= container.clientWidth");

    private static JsonObject CreateQrPayload(int capabilities) => new()
    {
        ["type"] = "qr",
        ["payloads"] = new JsonArray(new JsonObject
        {
            ["setup_pin_code"] = 20202021, ["discriminator"] = 3840, ["vendor_id"] = 0xFFF1, ["product_id"] = 0x8000, ["discovery_capabilities"] = capabilities
        })
    };

    private async Task<(string Name, MatterController Controller)> AddControllerAsync(FakeMatterServer server, string? threadBorderRouterUrl = null)
    {
        var (name, controller) = await _fixture.AddSubjectToRootAsync<MatterController>(controller =>
        {
            controller.ServerUrl = server.Url.ToString();
            controller.ThreadBorderRouterUrl = threadBorderRouterUrl;
        });
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Status == HomeBlaze.Abstractions.ServiceStatus.Running, () => controller.StatusMessage);
        return (name, controller);
    }

    // The page acts once its circuit runs and the controller shows itself connected, which enables the panel's buttons.
    private async Task<IPage> OpenReadyPageAsync(string name, ViewportSize? viewport = null)
    {
        var page = await _fixture.CreatePageAsync(viewport is null ? null : new() { ViewportSize = viewport });
        await page.GotoAsync($"{_fixture.ServerAddress}pages/{name}");
        await page.WaitUntilInteractiveAsync();
        await Assertions.Expect(page.GetByTestId("matter-page").GetByTestId("matter-connection").First).ToHaveTextAsync("Connected");
        return page;
    }

    private async Task<IPage> OpenWidgetPageAsync(string name)
    {
        await _fixture.WriteDemoPageAsync("Scratch.md", $"---\ntitle: Scratch\n---\n\n# Scratch\n\n:: HomeBlaze.Components.Widget Path=\"/{name}\"\n::\n");
        var page = await _fixture.CreatePageAsync();
        await page.GotoAsync($"{_fixture.ServerAddress}pages/Demo/Scratch.md");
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
