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

    [Fact]
    public async Task WhenAnUnconfiguredHubIsOnAPage_ThenItsWidgetShowsItDisconnectedWithTheReason()
    {
        // Arrange
        var (name, hub) = await _fixture.AddSubjectToRootAsync<ZWaveHub>();
        try
        {
            await _fixture.WriteDemoPageAsync(ScratchPage,
                $"---\ntitle: Scratch\n---\n\n# Scratch\n\n:: HomeBlaze.Components.Widget Path=\"/{name}\"\n::\n");
            var page = await _fixture.CreatePageAsync();

            // Act
            await page.GotoAsync($"{_fixture.ServerAddress}pages/Demo/{ScratchPage}");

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
    public async Task WhenADeviceOfAnUnconnectedHubIsOnAPage_ThenItsWidgetShowsItsNodeAndAnUnknownStatus()
    {
        // Arrange
        var (name, hub) = await _fixture.AddSubjectToRootAsync<ZWaveHub>();
        try
        {
            hub.Devices = new Dictionary<int, ZWaveDevice> { [20] = new(hub, 20) };
            await _fixture.WriteDemoPageAsync(ScratchPage,
                $"---\ntitle: Scratch\n---\n\n# Scratch\n\n:: HomeBlaze.Components.Widget Path=\"/{name}/Devices[20]\"\n::\n");
            var page = await _fixture.CreatePageAsync();

            // Act
            await page.GotoAsync($"{_fixture.ServerAddress}pages/Demo/{ScratchPage}");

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
}
