using HomeBlaze.E2E.Tests.Infrastructure;
using Microsoft.Playwright;
using Namotion.Devices.ZWave;

namespace HomeBlaze.E2E.Tests;

/// <summary>
/// Smoke tests of the Z-Wave components. None of them configures a connection, so no hub opens a port.
/// </summary>
[Collection(nameof(PlaywrightCollection))]
[Trait("Category", "Integration")]
public class ZWaveHubTests
{
    private const int Timeout = 30000;

    // A page of the test data that tests may overwrite.
    private const string ScratchPage = "Scratch.md";

    private readonly PlaywrightFixture _fixture;

    public ZWaveHubTests(PlaywrightFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task WhenAZWaveHubIsPicked_ThenItsSetupOffersASerialPortAndANetworkBridge()
    {
        // Arrange
        var page = await _fixture.CreatePageAsync();
        await SubjectSetupDialogTests.OpenDialogAsync(_fixture, page);
        await SubjectSetupDialogTests.PickTypeAsync(page, "zwavehub");
        var dialog = SubjectSetupDialogTests.Dialog(page);
        await Assertions.Expect(SubjectSetupDialogTests.DialogTitle(page)).ToHaveTextAsync("Create Z-Wave hub", new() { Timeout = Timeout });
        await Assertions.Expect(dialog.Locator("[data-testid='zwave-connection-port-name']")).ToBeVisibleAsync(new() { Timeout = Timeout });
        await Assertions.Expect(SubjectSetupDialogTests.CreateButton(page)).ToBeDisabledAsync(new() { Timeout = Timeout });

        // Act
        await dialog.Locator("[data-testid='zwave-connection-network']").ClickAsync();
        await dialog.GetByLabel("Host", new() { Exact = true }).FillAsync("127.0.0.1");
        await dialog.GetByLabel("Port", new() { Exact = true }).FillAsync("3333");

        // Assert
        await Assertions.Expect(dialog.Locator("[data-testid='zwave-connection-port-name']")).ToHaveCountAsync(0, new() { Timeout = Timeout });
        await Assertions.Expect(SubjectSetupDialogTests.CreateButton(page)).ToBeEnabledAsync(new() { Timeout = Timeout });
    }

    [Theory]
    [InlineData("0")]
    [InlineData("65536")]
    public async Task WhenTheBridgePortIsOutOfRange_ThenTheFieldKeepsItWithAnErrorAndCreateStaysDisabled(string port)
    {
        // Arrange
        var page = await _fixture.CreatePageAsync();
        await SubjectSetupDialogTests.OpenDialogAsync(_fixture, page);
        await SubjectSetupDialogTests.PickTypeAsync(page, "zwavehub");
        var dialog = SubjectSetupDialogTests.Dialog(page);
        await dialog.Locator("[data-testid='zwave-connection-network']").ClickAsync();
        await dialog.GetByLabel("Host", new() { Exact = true }).FillAsync("127.0.0.1");
        var portInput = dialog.GetByLabel("Port", new() { Exact = true });

        // Act
        await portInput.FillAsync(port);
        await portInput.BlurAsync();

        // Assert
        await Assertions.Expect(dialog.GetByText("Set a port from 1 to 65535")).ToBeVisibleAsync(new() { Timeout = Timeout });
        await Assertions.Expect(portInput).ToHaveValueAsync(port);
        await Assertions.Expect(SubjectSetupDialogTests.CreateButton(page)).ToBeDisabledAsync();
    }

    [Fact]
    public async Task WhenAnUnconfiguredHubIsOnAPage_ThenItsWidgetShowsItDisconnectedWithTheReason()
    {
        // Arrange
        var (name, hub) = await _fixture.AddSubjectToRootAsync<ZWaveHub>();
        try
        {
            // Act
            var page = await OpenWidgetPageAsync($"/{name}");

            // Assert
            var widget = page.Locator("[data-testid='zwave-hub-widget']");
            await Assertions.Expect(widget.Locator("[data-testid='zwave-hub-widget-connection']")).ToHaveTextAsync("Disconnected", new() { Timeout = Timeout });
            await Assertions.Expect(widget.Locator("[data-testid='zwave-hub-widget-message']")).ToContainTextAsync("serial port", new() { Timeout = Timeout });
            await Assertions.Expect(widget.Locator("[data-testid='zwave-hub-widget-alive']")).ToContainTextAsync("0");
            Assert.False(hub.IsConnected);
        }
        finally
        {
            _fixture.RemoveSubjectFromRoot(name, hub);
        }
    }

    [Fact]
    public async Task WhenAHubHasAHiddenNode_ThenItsEditDialogShowsHiddenAsTheStatusOfTheNode()
    {
        // Arrange
        var (name, hub) = await _fixture.AddSubjectToRootAsync<ZWaveHub>();
        try
        {
            hub.NetworkNodeIds = [20, 31];
            hub.DeviceConfigurations = new Dictionary<int, ZWaveDeviceConfiguration> { [31] = new() { IsHidden = true } };
            hub.Devices = new Dictionary<int, ZWaveDevice> { [20] = new(hub, 20) };
            var page = await _fixture.CreatePageAsync();
            await page.GotoAsync($"{_fixture.ServerAddress}browser/{name}");
            await page.WaitUntilInteractiveAsync(Timeout);
            var pane = page.Locator("#scrollContainer [data-testid='subject-pane']").Last;

            // Act
            await pane.GetByRole(AriaRole.Button, new() { Name = "Edit", Exact = true }).ClickAsync();
            var dialog = page.GetByRole(AriaRole.Dialog);
            await ZWaveEditTests.OpenTabAsync(dialog, "Devices", ZWaveEditTests.DevicesTab);

            // Assert
            var table = dialog.Locator("[data-testid='zwave-device-table']");
            var hiddenRow = table.Locator("tbody tr").Filter(new() { Has = page.GetByLabel("Hide node 31", new() { Exact = true }) });
            await Assertions.Expect(hiddenRow.Locator("td").Nth(1)).ToHaveTextAsync("-", new() { Timeout = Timeout });
            await Assertions.Expect(hiddenRow.Locator("td").Nth(2)).ToHaveTextAsync("hidden");
            var shownRow = table.Locator("tbody tr").Filter(new() { Has = page.GetByLabel("Hide node 20", new() { Exact = true }) });
            await Assertions.Expect(shownRow.Locator("td").Nth(2)).ToHaveTextAsync("-");
        }
        finally
        {
            _fixture.RemoveSubjectFromRoot(name, hub);
        }
    }

    [Fact]
    public async Task WhenADeviceOfAnUnconnectedHubIsOnAPage_ThenItsWidgetShowsItsNodeAndAnUnknownStatus()
    {
        // Arrange
        var (name, hub) = await _fixture.AddSubjectToRootAsync<ZWaveHub>();
        try
        {
            hub.Devices = new Dictionary<int, ZWaveDevice> { [20] = new(hub, 20) };

            // Act
            var page = await OpenWidgetPageAsync($"/{name}/Devices[20]");

            // Assert
            var widget = page.Locator("[data-testid='zwave-device-widget']");
            await Assertions.Expect(widget).ToContainTextAsync("Node 20", new() { Timeout = Timeout });
            await Assertions.Expect(widget.Locator("[data-testid='zwave-device-widget-status']")).ToHaveTextAsync("Unknown");
        }
        finally
        {
            _fixture.RemoveSubjectFromRoot(name, hub);
        }
    }

    private async Task<IPage> OpenWidgetPageAsync(string path)
    {
        await _fixture.WriteDemoPageAsync(ScratchPage,
            $"---\ntitle: Scratch\n---\n\n# Scratch\n\n:: HomeBlaze.Components.Widget Path=\"{path}\"\n::\n");
        var page = await _fixture.CreatePageAsync();
        await page.GotoAsync($"{_fixture.ServerAddress}pages/Demo/{ScratchPage}");
        return page;
    }
}
