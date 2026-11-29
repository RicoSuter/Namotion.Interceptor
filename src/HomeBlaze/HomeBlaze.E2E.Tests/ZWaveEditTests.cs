using System.Text.Json;
using HomeBlaze.E2E.Tests.Infrastructure;
using HomeBlaze.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Namotion.Devices.ZWave;
using Namotion.ZWave.DeviceDatabase;

namespace HomeBlaze.E2E.Tests;

/// <summary>
/// Tests of the Z-Wave edit dialogs. A hub has no connection or a serial port that cannot exist, so no hub opens a stick;
/// a test that needs a connected hub sets the state a connection sets.
/// </summary>
[Collection(nameof(PlaywrightCollection))]
[Trait("Category", "Integration")]
public class ZWaveEditTests
{
    private const int Timeout = 30000;
    private const string MissingPort = "/dev/zwave-e2e-does-not-exist";

    internal const string HubTab = "zwave-hub-edit-hub-tab";
    internal const string DevicesTab = "zwave-hub-edit-devices-tab";
    internal const string GeneralTab = "zwave-device-edit-general-tab";
    internal const string DeviceTab = "zwave-device-edit-device-tab";
    internal const string ConfigurationTab = "zwave-device-edit-configuration-tab";

    private readonly PlaywrightFixture _fixture;

    public ZWaveEditTests(PlaywrightFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task WhenAConfigurationParameterIsEntered_ThenTheFormValidatesItAndCancelingTheConfirmationSendsNothing()
    {
        // Arrange
        var (name, hub) = await _fixture.AddSubjectToRootAsync<ZWaveHub>();
        try
        {
            hub.Devices = new Dictionary<int, ZWaveDevice>
            {
                [20] = new(hub, 20)
                {
                    DeviceDescription = new ZWaveDeviceDescription(
                        0x0086, 0x0003, 0x0060, "Aeotec", "Smart Switch 6", "Plug-in switch", new(1, 0), new(255, 255),
                        "Press the button once.", null, null, null, null, [])
                }
            };
            hub.IsConnected = true;
            var page = await _fixture.CreatePageAsync();
            var dialog = await OpenEditDialogAsync(page, $"{name}/Devices/20", 3);
            var setButton = dialog.GetByRole(AriaRole.Button, new() { Name = "Set", Exact = true });
            var number = dialog.GetByLabel("Number", new() { Exact = true });
            var value = dialog.GetByLabel("Value", new() { Exact = true });

            // Act & Assert
            await Assertions.Expect(dialog.GetByRole(AriaRole.Button, new() { Name = "Refresh", Exact = true })).ToBeDisabledAsync(new() { Timeout = Timeout });
            await Assertions.Expect(dialog.GetByRole(AriaRole.Button, new() { Name = "Interview Again", Exact = true })).ToBeEnabledAsync();

            await OpenTabAsync(dialog, "Device", DeviceTab);
            await Assertions.Expect(dialog.Locator("[data-testid='zwave-device-edit-description']")).ToHaveTextAsync("Aeotec Smart Switch 6: Plug-in switch", new() { Timeout = Timeout });
            await Assertions.Expect(dialog.GetByText("Press the button once.")).ToBeVisibleAsync();

            await OpenTabAsync(dialog, "Configuration", ConfigurationTab);
            await Assertions.Expect(number).ToHaveValueAsync(string.Empty);
            await Assertions.Expect(setButton).ToBeDisabledAsync();

            await number.FillAsync("256");
            await number.BlurAsync();
            await Assertions.Expect(dialog.GetByText("Set a number from 0 to 255")).ToBeVisibleAsync(new() { Timeout = Timeout });
            await Assertions.Expect(number).ToHaveValueAsync("256");

            await number.FillAsync("5");
            await value.FillAsync("128");
            await value.BlurAsync();
            await Assertions.Expect(dialog.GetByText("Set a value from -128 to 127")).ToBeVisibleAsync(new() { Timeout = Timeout });
            await Assertions.Expect(value).ToHaveValueAsync("128");
            await Assertions.Expect(setButton).ToBeDisabledAsync();

            await value.FillAsync("-2");
            await Assertions.Expect(dialog.GetByText("-128 to 127; a manual's 128 to 255 is entered minus 256")).ToBeVisibleAsync(new() { Timeout = Timeout });
            await Assertions.Expect(setButton).ToBeEnabledAsync();

            await setButton.ClickAsync();
            var confirmation = page.GetByRole(AriaRole.Dialog).Filter(new() { HasText = "Set parameter 5 of Smart Switch 6 (20) to -2 (1 byte)?" });
            await Assertions.Expect(confirmation).ToBeVisibleAsync(new() { Timeout = Timeout });
            await confirmation.GetByRole(AriaRole.Button, new() { Name = "Cancel", Exact = true }).ClickAsync();
            await Assertions.Expect(confirmation).ToHaveCountAsync(0, new() { Timeout = Timeout });
            await Assertions.Expect(setButton).ToBeEnabledAsync();

            // The confirmed request fails at once, as no stick is connected: its message is the only one, so the canceled
            // request, which ran before it on the circuit, sent nothing.
            await setButton.ClickAsync();
            await Assertions.Expect(confirmation).ToBeVisibleAsync(new() { Timeout = Timeout });
            await confirmation.GetByRole(AriaRole.Button, new() { Name = "Set", Exact = true }).ClickAsync();
            var snackbars = page.Locator(".mud-snackbar-content-message");
            await Assertions.Expect(snackbars).ToHaveTextAsync("The Z-Wave stick is not connected.", new() { Timeout = Timeout });
            await Assertions.Expect(snackbars).ToHaveCountAsync(1);
        }
        finally
        {
            _fixture.RemoveSubjectFromRoot(name, hub);
        }
    }

    [Fact]
    public async Task WhenTheStickBelongsToAnotherNetwork_ThenTheDeviceDialogShowsNoNameAndRefusesToSave()
    {
        // Arrange
        var (name, hub) = await _fixture.AddSubjectToRootAsync<ZWaveHub>();
        try
        {
            hub.HomeId = 0x12345678;
            hub.ConnectedHomeId = 0xC0FFEE01;
            hub.DeviceConfigurations = new Dictionary<int, ZWaveDeviceConfiguration> { [20] = new() { Name = "Plug" } };
            hub.Devices = new Dictionary<int, ZWaveDevice> { [20] = new(hub, 20) };
            var page = await _fixture.CreatePageAsync();
            var dialog = await OpenEditDialogAsync(page, $"{name}/Devices/20", 3);
            await Assertions.Expect(dialog.Locator($"[data-testid='{GeneralTab}']")).ToBeVisibleAsync(new() { Timeout = Timeout });
            var nameInput = dialog.GetByLabel("Name", new() { Exact = true });
            await Assertions.Expect(nameInput).ToHaveValueAsync(string.Empty, new() { Timeout = Timeout });

            // Act
            await nameInput.FillAsync("Other");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();

            // Assert
            var snackbars = page.Locator(".mud-snackbar-content-message");
            await Assertions.Expect(snackbars).ToContainTextAsync("The stick belongs to another network than the configured one", new() { Timeout = Timeout });
            await Assertions.Expect(snackbars).ToHaveCountAsync(1);
            Assert.Equal("Plug", hub.DeviceConfigurations[20].Name);
        }
        finally
        {
            _fixture.RemoveSubjectFromRoot(name, hub);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenAConfiguredNodeIsNotInTheNetwork_ThenItIsShownAsSuchWithItsRemoveButtonOnlyWhileConnected(bool isConnected)
    {
        // Arrange
        var (name, hub) = await _fixture.AddSubjectToRootAsync<ZWaveHub>();
        try
        {
            hub.NetworkNodeIds = [20];
            hub.DeviceConfigurations = new Dictionary<int, ZWaveDeviceConfiguration> { [99] = new() { Name = "Gone" } };
            hub.Devices = new Dictionary<int, ZWaveDevice> { [20] = new(hub, 20) };
            hub.IsConnected = isConnected;
            var page = await _fixture.CreatePageAsync();

            // Act
            var dialog = await OpenEditDialogAsync(page, name, 2);
            await OpenTabAsync(dialog, "Devices", DevicesTab);

            // Assert
            var row = dialog.Locator("[data-testid='zwave-device-table'] tbody tr").Filter(new() { Has = page.GetByLabel("Hide node 99", new() { Exact = true }) });
            await Assertions.Expect(row.Locator("td").Nth(2)).ToHaveTextAsync(isConnected ? "not in the network" : "-", new() { Timeout = Timeout });
            await Assertions.Expect(dialog.GetByLabel("Remove node 99", new() { Exact = true })).ToHaveCountAsync(isConnected ? 1 : 0);
        }
        finally
        {
            _fixture.RemoveSubjectFromRoot(name, hub);
        }
    }

    [Fact]
    public async Task WhenTheHubConnectsWhileItsEditDialogIsOpen_ThenOnlyTheConfiguredNodeThatIsNotInTheNetworkIsShownAsSuch()
    {
        // Arrange
        var (name, hub) = await _fixture.AddSubjectToRootAsync<ZWaveHub>();
        try
        {
            hub.DeviceConfigurations = new Dictionary<int, ZWaveDeviceConfiguration>
            {
                [20] = new() { Name = "Plug" },
                [99] = new() { Name = "Gone" }
            };
            var page = await _fixture.CreatePageAsync();
            var dialog = await OpenEditDialogAsync(page, name, 2);
            await OpenTabAsync(dialog, "Devices", DevicesTab);
            var notInNetwork = dialog.GetByText("not in the network", new() { Exact = true });
            await Assertions.Expect(dialog.GetByLabel("Hide node 20", new() { Exact = true })).ToBeVisibleAsync(new() { Timeout = Timeout });
            await Assertions.Expect(notInNetwork).ToHaveCountAsync(0);

            // Act: the state a connect sets; the dialog does not observe the hub, so an edit renders it again.
            hub.NetworkNodeIds = [20];
            hub.Devices = new Dictionary<int, ZWaveDevice> { [20] = new(hub, 20) };
            hub.IsConnected = true;
            await dialog.GetByLabel("Name of node 20", new() { Exact = true }).FillAsync("Plug 2");

            // Assert
            await Assertions.Expect(dialog.GetByLabel("Remove node 99", new() { Exact = true })).ToHaveCountAsync(1, new() { Timeout = Timeout });
            await Assertions.Expect(notInNetwork).ToHaveCountAsync(1);
            await Assertions.Expect(dialog.GetByLabel("Remove node 20", new() { Exact = true })).ToHaveCountAsync(0);
        }
        finally
        {
            _fixture.RemoveSubjectFromRoot(name, hub);
        }
    }

    [Fact]
    public async Task WhenTheEditDialogIsClosedUnderTheConfirmationAndTheParameterIsThenConfirmed_ThenNoMessageIsShown()
    {
        // Arrange
        var (name, hub) = await _fixture.AddSubjectToRootAsync<ZWaveHub>();
        try
        {
            hub.Devices = new Dictionary<int, ZWaveDevice> { [20] = new(hub, 20) };
            hub.IsConnected = true;
            var page = await _fixture.CreatePageAsync();
            var dialog = await OpenEditDialogAsync(page, $"{name}/Devices/20", 3);
            var confirmation = page.GetByRole(AriaRole.Dialog).Filter(new() { HasText = "Check the device's manual" });
            await SetParameterUntilConfirmationAsync(dialog, confirmation, "7");

            // Act: the click bypasses the confirmation's overlay, as when the dialog closes otherwise meanwhile.
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Cancel", Exact = true }).DispatchEventAsync("click");
            await Assertions.Expect(dialog).ToHaveCountAsync(0, new() { Timeout = Timeout });
            await confirmation.GetByRole(AriaRole.Button, new() { Name = "Set", Exact = true }).ClickAsync();
            await Assertions.Expect(confirmation).ToHaveCountAsync(0, new() { Timeout = Timeout });

            // Assert: a second request on the same circuit fails at once, as no stick is connected; its message is the
            // only one, so the request of the closed dialog, which ran before it, showed none.
            var reopened = await ClickEditAsync(page);
            await SetParameterUntilConfirmationAsync(reopened, confirmation, "8");
            await confirmation.GetByRole(AriaRole.Button, new() { Name = "Set", Exact = true }).ClickAsync();
            var snackbars = page.Locator(".mud-snackbar-content-message");
            await Assertions.Expect(snackbars).ToHaveTextAsync("The Z-Wave stick is not connected.", new() { Timeout = Timeout });
            await Assertions.Expect(snackbars).ToHaveCountAsync(1);
        }
        finally
        {
            _fixture.RemoveSubjectFromRoot(name, hub);
        }
    }

    [Fact]
    public async Task WhenTwoTabsEditTheDevicesOfTheSameHub_ThenTheSecondSaveKeepsTheNameTheFirstSaved()
    {
        // Arrange
        await using var stored = await _fixture.AddStoredSubjectAsync<ZWaveHub>(hub => hub.PortName = MissingPort);
        stored.Subject.NetworkNodeIds = [20, 21];
        var firstPage = await _fixture.CreatePageAsync();
        var secondPage = await firstPage.Context.NewPageAsync();
        var firstDialog = await OpenEditDialogAsync(firstPage, stored.Name, 2);
        await OpenTabAsync(firstDialog, "Devices", DevicesTab);
        var secondDialog = await OpenEditDialogAsync(secondPage, stored.Name, 2);
        await OpenTabAsync(secondDialog, "Devices", DevicesTab);
        await firstDialog.GetByLabel("Name of node 20", new() { Exact = true }).FillAsync("First tab");
        await secondDialog.GetByLabel("Name of node 21", new() { Exact = true }).FillAsync("Second tab");

        // Act
        await firstDialog.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
        await Assertions.Expect(firstDialog).ToHaveCountAsync(0, new() { Timeout = Timeout });
        await WaitForDeviceConfigurationsAsync(stored.FilePath, configurations => configurations.TryGetProperty("20", out _));
        await secondDialog.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
        await Assertions.Expect(secondDialog).ToHaveCountAsync(0, new() { Timeout = Timeout });

        // Assert
        var configurations = await WaitForDeviceConfigurationsAsync(stored.FilePath, configurations => configurations.TryGetProperty("21", out _));
        Assert.Equal("First tab", configurations.GetProperty("20").GetProperty("name").GetString());
        Assert.Equal("Second tab", configurations.GetProperty("21").GetProperty("name").GetString());
    }

    [Fact]
    public async Task WhenTheTabIsSwitchedWithAnUnsavedName_ThenTheNameIsKeptAndSavedFromTheOtherTab()
    {
        // Arrange
        await using var stored = await _fixture.AddStoredSubjectAsync<ZWaveHub>(hub => hub.PortName = MissingPort);
        stored.Subject.NetworkNodeIds = [20];
        var page = await _fixture.CreatePageAsync();
        var dialog = await OpenEditDialogAsync(page, stored.Name, 2);
        await OpenTabAsync(dialog, "Devices", DevicesTab);
        var nameInput = dialog.GetByLabel("Name of node 20", new() { Exact = true });
        await nameInput.FillAsync("Kitchen plug");

        // Act
        await OpenTabAsync(dialog, "Hub", HubTab);
        await OpenTabAsync(dialog, "Devices", DevicesTab);
        await Assertions.Expect(nameInput).ToHaveValueAsync("Kitchen plug", new() { Timeout = Timeout });
        await OpenTabAsync(dialog, "Hub", HubTab);
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
        await Assertions.Expect(dialog).ToHaveCountAsync(0, new() { Timeout = Timeout });

        // Assert
        var configurations = await WaitForDeviceConfigurationsAsync(stored.FilePath, configurations => configurations.TryGetProperty("20", out _));
        Assert.Equal("Kitchen plug", configurations.GetProperty("20").GetProperty("name").GetString());
    }

    [Fact]
    public async Task WhenAHubWithDeviceNamesAndHiddenDevicesIsStored_ThenTheFileKeepsThemAndReadsBack()
    {
        // Arrange
        var deviceConfigurations = new Dictionary<int, ZWaveDeviceConfiguration>
        {
            [20] = new() { Name = "Plug" },
            [31] = new() { IsHidden = true }
        };

        // Act
        await using var stored = await _fixture.AddStoredSubjectAsync<ZWaveHub>(hub =>
        {
            hub.PortName = MissingPort;
            hub.DeviceConfigurations = deviceConfigurations;
        });

        // Assert
        var configurations = await WaitForDeviceConfigurationsAsync(stored.FilePath, configurations => configurations.TryGetProperty("31", out _));
        Assert.Equal("Plug", configurations.GetProperty("20").GetProperty("name").GetString());
        Assert.True(configurations.GetProperty("31").GetProperty("isHidden").GetBoolean());
        var serializer = _fixture.ServerServices.GetRequiredService<ConfigurableSubjectSerializer>();
        var loaded = Assert.IsType<ZWaveHub>(serializer.Deserialize(await _fixture.ReadFileAsync(stored.FilePath)));
        try
        {
            Assert.Equal(deviceConfigurations, loaded.DeviceConfigurations);
        }
        finally
        {
            loaded.Dispose();
        }
    }

    private async Task<JsonElement> WaitForDeviceConfigurationsAsync(string path, Func<JsonElement, bool> isExpected)
    {
        var text = await _fixture.WaitForFileTextAsync(path, written =>
        {
            try
            {
                using var document = JsonDocument.Parse(written);
                return document.RootElement.TryGetProperty("deviceConfigurations", out var configurations) && isExpected(configurations);
            }
            catch (JsonException)
            {
                return false;
            }
        }, $"The hub file {path} did not get the expected device configurations");

        using var document = JsonDocument.Parse(text);
        return document.RootElement.GetProperty("deviceConfigurations").Clone();
    }

    private async Task<ILocator> OpenEditDialogAsync(IPage page, string path, int paneCount)
    {
        await page.GotoAsync($"{_fixture.ServerAddress}browser/{path}");
        await page.WaitUntilInteractiveAsync(Timeout);
        var panes = page.Locator("#scrollContainer [data-testid='subject-pane']");
        await Assertions.Expect(panes).ToHaveCountAsync(paneCount, new() { Timeout = Timeout });
        return await ClickEditAsync(page);
    }

    // Opens the edit dialog of the last pane without loading the page again, so that it runs on the same circuit.
    private static async Task<ILocator> ClickEditAsync(IPage page)
    {
        await page.Locator("#scrollContainer [data-testid='subject-pane']").Last.GetByRole(AriaRole.Button, new() { Name = "Edit", Exact = true }).ClickAsync();
        var dialog = page.GetByRole(AriaRole.Dialog).Filter(new() { Has = page.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }) });
        await Assertions.Expect(dialog.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true })).ToBeVisibleAsync(new() { Timeout = Timeout });
        return dialog;
    }

    // Opens a tab of an edit dialog and waits until its panel is shown, so that the next step acts on a ready panel.
    internal static async Task OpenTabAsync(ILocator dialog, string tab, string panelTestId)
    {
        await dialog.GetByRole(AriaRole.Tab, new() { Name = tab, Exact = true }).ClickAsync();
        await Assertions.Expect(dialog.Locator($"[data-testid='{panelTestId}']")).ToBeVisibleAsync(new() { Timeout = Timeout });
    }

    private static async Task SetParameterUntilConfirmationAsync(ILocator dialog, ILocator confirmation, string number)
    {
        await OpenTabAsync(dialog, "Configuration", ConfigurationTab);
        await dialog.GetByLabel("Number", new() { Exact = true }).FillAsync(number);
        await dialog.GetByLabel("Value", new() { Exact = true }).FillAsync("3");
        var setButton = dialog.GetByRole(AriaRole.Button, new() { Name = "Set", Exact = true });
        await Assertions.Expect(setButton).ToBeEnabledAsync(new() { Timeout = Timeout });
        await setButton.ClickAsync();
        await Assertions.Expect(confirmation).ToBeVisibleAsync(new() { Timeout = Timeout });
    }
}
