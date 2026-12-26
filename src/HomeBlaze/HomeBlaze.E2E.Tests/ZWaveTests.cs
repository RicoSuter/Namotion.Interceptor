using System.Text.Json;
using System.Text.RegularExpressions;
using HomeBlaze.Abstractions.Sensors;
using HomeBlaze.E2E.Tests.Infrastructure;
using Microsoft.Playwright;
using Namotion.Devices.ZWave;
using Namotion.Devices.ZWave.Mapping;
using Namotion.ZWave;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.DeviceDatabase;

namespace HomeBlaze.E2E.Tests;

/// <summary>
/// Tests of the Z-Wave widgets and dialogs. A hub has no connection or a serial port that cannot exist, so no hub opens a stick;
/// a test that needs a connected hub sets the state a connection sets.
/// </summary>
[Collection(nameof(PlaywrightCollection))]
[Trait("Category", "Integration")]
public partial class ZWaveTests
{
    private const int Timeout = 30000;
    private const string MissingPort = "/dev/zwave-e2e-does-not-exist";

    // A page of the test data that tests may overwrite.
    private const string ScratchPage = "Scratch.md";

    private const string DevicesTab = "zwave-hub-edit-devices-tab";
    private const string GeneralTab = "zwave-device-edit-general-tab";
    private const string DeviceTab = "zwave-device-edit-device-tab";
    private const string ConfigurationTab = "zwave-device-edit-configuration-tab";

    private readonly PlaywrightFixture _fixture;

    public ZWaveTests(PlaywrightFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task WhenAZWaveHubIsCreatedForANetworkBridge_ThenOnlyAValidPortEnablesCreate()
    {
        // Arrange
        var page = await _fixture.CreatePageAsync();
        await SubjectSetupDialogTests.OpenDialogAsync(_fixture, page);
        await SubjectSetupDialogTests.PickTypeAsync(page, "zwavehub");
        var dialog = SubjectSetupDialogTests.Dialog(page);
        var createButton = SubjectSetupDialogTests.CreateButton(page);
        var portName = dialog.Locator("[data-testid='zwave-connection-port-name']");
        var port = dialog.GetByLabel("Port", new() { Exact = true });
        var portError = dialog.GetByText("Set a port from 1 to 65535", new() { Exact = true });
        await Assertions.Expect(SubjectSetupDialogTests.DialogTitle(page)).ToHaveTextAsync("Create Z-Wave hub", new() { Timeout = Timeout });
        await Assertions.Expect(portName).ToBeVisibleAsync(new() { Timeout = Timeout });
        await Assertions.Expect(createButton).ToBeDisabledAsync(new() { Timeout = Timeout });

        // Act & Assert
        await dialog.Locator("[data-testid='zwave-connection-network']").ClickAsync();
        await dialog.GetByLabel("Host", new() { Exact = true }).FillAsync("127.0.0.1");
        await Assertions.Expect(portName).ToHaveCountAsync(0, new() { Timeout = Timeout });

        foreach (var invalidPort in new[] { "0", "65536" })
        {
            await port.FillAsync(invalidPort);
            await port.BlurAsync();
            await Assertions.Expect(portError).ToBeVisibleAsync(new() { Timeout = Timeout });
            await Assertions.Expect(port).ToHaveValueAsync(invalidPort);
            await Assertions.Expect(createButton).ToBeDisabledAsync();
        }

        await port.FillAsync("3333");
        await port.BlurAsync();
        await Assertions.Expect(createButton).ToBeEnabledAsync(new() { Timeout = Timeout });
        await Assertions.Expect(portError).ToHaveCountAsync(0);
    }

    /// <summary>The server runs on this machine, so it lists the same ports as the test; CI runners usually have none.</summary>
    [Fact]
    public async Task WhenAZWaveHubIsCreated_ThenThePortsFoundOrTheWayToGetOneIsShown()
    {
        // Arrange
        var hasPorts = ZWaveSerialPorts.GetPortNames().Length > 0;
        var page = await _fixture.CreatePageAsync();

        // Act
        await SubjectSetupDialogTests.OpenDialogAsync(_fixture, page);
        await SubjectSetupDialogTests.PickTypeAsync(page, "zwavehub");
        var dialog = SubjectSetupDialogTests.Dialog(page);
        await Assertions.Expect(dialog.Locator("[data-testid='zwave-connection-port-name']")).ToBeVisibleAsync(new() { Timeout = Timeout });

        // Assert
        await Assertions.Expect(dialog.GetByText("On Linux, a stick is listed by its /dev/serial/by-id/ path, which stays the same when it is replugged; its short name can change.")).ToHaveCountAsync(hasPorts ? 1 : 0, new() { Timeout = Timeout });
        var hint = dialog.Locator(".mud-alert").Filter(new() { HasText = "No serial port found." });
        await Assertions.Expect(hint).ToHaveCountAsync(hasPorts ? 0 : 1);
        if (!hasPorts)
        {
            var link = hint.GetByRole(AriaRole.Link, new() { Name = "Installation" });
            await Assertions.Expect(link).ToHaveAttributeAsync("href", "/pages/Docs/administration/installation.md#hardware-and-discovery");
            await Assertions.Expect(link).ToHaveAttributeAsync("target", "_blank");
        }
    }

    [Fact]
    public async Task WhenAHubAndAnAliveDeviceAreOnAPageWithoutAConnection_ThenBothAreDisconnectedAndOnlyTheAlarmIsInTheErrorColor()
    {
        // Arrange
        var (name, hub) = await _fixture.AddSubjectToRootAsync<ZWaveHub>();
        try
        {
            var device = new ZWaveDevice(hub, 20) { Status = ZWaveNodeStatus.Alive };
            device.DoorSensors = new Dictionary<int, ZWaveDoorSensor> { [0] = new(device, new(ZWaveComponentKind.DoorSensor, 0), ZWaveCommandClassId.Notification) { DoorState = DoorState.Open } };
            device.Tamper = new(device, new(ZWaveComponentKind.Tamper, 0), ZWaveCommandClassId.Notification) { IsTampered = true };
            hub.Devices = new Dictionary<int, ZWaveDevice> { [20] = device };
            await _fixture.WriteDemoPageAsync(ScratchPage,
                $"---\ntitle: Scratch\n---\n\n:: HomeBlaze.Components.Widget Path=\"/{name}\"\n::\n\n:: HomeBlaze.Components.Widget Path=\"/{name}/Devices[20]\"\n::\n");
            var page = await _fixture.CreatePageAsync();

            // Act
            await page.GotoAsync($"{_fixture.ServerAddress}pages/Demo/{ScratchPage}");

            // Assert
            await Assertions.Expect(page.Locator("[data-testid='zwave-hub-widget']")).ToContainTextAsync("Disconnected", new() { Timeout = Timeout });
            var deviceWidget = page.Locator("[data-testid='zwave-device-widget']");
            await Assertions.Expect(deviceWidget).ToContainTextAsync("Disconnected", new() { Timeout = Timeout });
            var door = GetFigureValue(deviceWidget, "Door");
            await Assertions.Expect(door).ToHaveTextAsync("Open");
            await Assertions.Expect(door).Not.ToHaveClassAsync(ErrorColor());
            var tamper = GetFigureValue(deviceWidget, "Tamper");
            await Assertions.Expect(tamper).ToHaveTextAsync("Detected");
            await Assertions.Expect(tamper).ToHaveClassAsync(ErrorColor());
        }
        finally
        {
            _fixture.RemoveSubjectFromRoot(name, hub);
        }
    }

    [Fact]
    public async Task WhenASleepingDeviceWasNeverHeardFrom_ThenItsWidgetShowsItAsleepAndSaysToWakeIt()
    {
        // Arrange
        var (name, hub) = await _fixture.AddSubjectToRootAsync<ZWaveHub>();
        try
        {
            hub.Devices = new Dictionary<int, ZWaveDevice>
            {
                [30] = new(hub, 30) { Status = ZWaveNodeStatus.Asleep, InterviewStage = ZWaveInterviewStage.ProtocolInfo, InterviewOutcome = ZWaveInterviewOutcome.WaitingForNode }
            };
            hub.IsConnected = true;
            await _fixture.WriteDemoPageAsync(ScratchPage, $"---\ntitle: Scratch\n---\n\n:: HomeBlaze.Components.Widget Path=\"/{name}/Devices[30]\"\n::\n");
            var page = await _fixture.CreatePageAsync();

            // Act
            await page.GotoAsync($"{_fixture.ServerAddress}pages/Demo/{ScratchPage}");

            // Assert
            var widget = page.Locator("[data-testid='zwave-device-widget']");
            await Assertions.Expect(widget.Locator(".mud-alert")).ToHaveTextAsync(hub.Devices[30].InterviewMessage!, new() { Timeout = Timeout });
            await Assertions.Expect(widget.Locator(".mud-chip")).ToHaveTextAsync("Asleep");
        }
        finally
        {
            _fixture.RemoveSubjectFromRoot(name, hub);
        }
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
            var valueRange = dialog.GetByText("-128 to 127; a manual's larger values are entered minus 256", new() { Exact = true });
            await Assertions.Expect(valueRange).ToBeVisibleAsync(new() { Timeout = Timeout });
            await Assertions.Expect(value).ToHaveAttributeAsync("aria-invalid", "true");
            await Assertions.Expect(value).ToHaveValueAsync("128");
            await Assertions.Expect(setButton).ToBeDisabledAsync();

            await value.FillAsync("-2");
            await Assertions.Expect(value).ToHaveAttributeAsync("aria-invalid", "false", new() { Timeout = Timeout });
            await Assertions.Expect(valueRange).ToBeVisibleAsync();
            await Assertions.Expect(setButton).ToBeEnabledAsync();

            await setButton.ClickAsync();
            var confirmation = page.GetByRole(AriaRole.Dialog).Filter(new() { HasText = "Set parameter 5 of Smart Switch 6 (20) to -2 (1 byte)?" });
            await Assertions.Expect(confirmation).ToBeVisibleAsync(new() { Timeout = Timeout });
            await confirmation.GetByRole(AriaRole.Button, new() { Name = "Cancel", Exact = true }).ClickAsync();
            await Assertions.Expect(confirmation).ToHaveCountAsync(0, new() { Timeout = Timeout });

            // The button is disabled until the handler of its click has ended, and a request fails at once, as no stick is
            // connected, so a request sent in spite of the cancel would already show its message.
            var snackbars = page.Locator(".mud-snackbar-content-message");
            await Assertions.Expect(setButton).ToBeEnabledAsync();
            await Assertions.Expect(snackbars).ToHaveCountAsync(0, new() { Timeout = AssertionTimeouts.Absence });

            // A confirmed request shows its error in the error dialog of the operation, and no success.
            await setButton.ClickAsync();
            await Assertions.Expect(confirmation).ToBeVisibleAsync(new() { Timeout = Timeout });
            await confirmation.GetByRole(AriaRole.Button, new() { Name = "Set", Exact = true }).ClickAsync();
            var error = page.GetByRole(AriaRole.Dialog).Filter(new() { HasText = "Set Configuration Parameter failed with an error." });
            await Assertions.Expect(error).ToContainTextAsync("The Z-Wave stick is not connected.", new() { Timeout = Timeout });
            await Assertions.Expect(snackbars).ToHaveCountAsync(0);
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

            // Assert: only the error dialog of the edit operation shows the reason, and the edit dialog stays open.
            var error = page.GetByRole(AriaRole.Dialog).Filter(new() { HasText = "Edit failed with an error." });
            await Assertions.Expect(error).ToContainTextAsync("The stick belongs to another network than the configured one", new() { Timeout = Timeout });
            var snackbars = page.Locator(".mud-snackbar-content-message");
            await Assertions.Expect(snackbars).ToHaveCountAsync(0);
            await Assertions.Expect(nameInput).ToHaveValueAsync("Other");
            Assert.Equal("Plug", hub.DeviceConfigurations[20].Name);
        }
        finally
        {
            _fixture.RemoveSubjectFromRoot(name, hub);
        }
    }

    [Fact]
    public async Task WhenTheHubConnectsWhileItsEditDialogIsOpen_ThenItsNodesAppearAndOnlyTheMissingOneIsNotInTheNetwork()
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

            // Act: the state a connect sets.
            hub.NetworkNodeIds = [20, 21];
            hub.Devices = new Dictionary<int, ZWaveDevice> { [20] = new(hub, 20) };
            hub.IsConnected = true;

            // Assert
            await Assertions.Expect(dialog.GetByLabel("Hide node 21", new() { Exact = true })).ToBeVisibleAsync(new() { Timeout = Timeout });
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
            await OpenTabAsync(dialog, "Configuration", ConfigurationTab);
            await dialog.GetByLabel("Number", new() { Exact = true }).FillAsync("7");
            await dialog.GetByLabel("Value", new() { Exact = true }).FillAsync("3");
            var setButton = dialog.GetByRole(AriaRole.Button, new() { Name = "Set", Exact = true });
            await Assertions.Expect(setButton).ToBeEnabledAsync(new() { Timeout = Timeout });
            await setButton.ClickAsync();
            await Assertions.Expect(confirmation).ToBeVisibleAsync(new() { Timeout = Timeout });

            // Act: the click bypasses the confirmation's overlay, as when the dialog closes otherwise meanwhile.
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Cancel", Exact = true }).DispatchEventAsync("click");
            await Assertions.Expect(dialog).ToHaveCountAsync(0, new() { Timeout = Timeout });
            await confirmation.GetByRole(AriaRole.Button, new() { Name = "Set", Exact = true }).ClickAsync();
            await Assertions.Expect(confirmation).ToHaveCountAsync(0, new() { Timeout = Timeout });

            // Assert: the circuit handles the click on Edit after the confirmation, and a request fails at once, as no stick
            // is connected, so a request sent for the closed dialog would already show its message.
            await ClickEditAsync(page);
            await Assertions.Expect(page.Locator(".mud-snackbar-content-message")).ToHaveCountAsync(0, new() { Timeout = AssertionTimeouts.Absence });
        }
        finally
        {
            _fixture.RemoveSubjectFromRoot(name, hub);
        }
    }

    [Fact]
    public async Task WhenTwoTabsEditTheSameHub_ThenTheSecondSaveKeepsTheOptionAndTheNameItDidNotChange()
    {
        // Arrange
        await using var stored = await _fixture.AddStoredSubjectAsync<ZWaveHub>(hub => hub.PortName = MissingPort);
        stored.Subject.NetworkNodeIds = [20, 21];
        var firstPage = await _fixture.CreatePageAsync();
        var secondPage = await firstPage.Context.NewPageAsync();
        var firstDialog = await OpenEditDialogAsync(firstPage, stored.Name, 2);
        var firstLifeline = firstDialog.GetByLabel("Add the controller to a device's lifeline when it is missing", new() { Exact = true });
        await firstLifeline.UncheckAsync(new() { Timeout = Timeout });
        await Assertions.Expect(firstLifeline).Not.ToBeCheckedAsync(new() { Timeout = Timeout });
        await OpenTabAsync(firstDialog, "Devices", DevicesTab);
        var secondDialog = await OpenEditDialogAsync(secondPage, stored.Name, 2);
        await OpenTabAsync(secondDialog, "Devices", DevicesTab);
        await firstDialog.GetByLabel("Name of node 20", new() { Exact = true }).FillAsync("First tab");

        // An edit that returns to the current value is no change.
        var secondName20 = secondDialog.GetByLabel("Name of node 20", new() { Exact = true });
        await secondName20.FillAsync("Discarded");
        await secondName20.FillAsync(string.Empty);
        await secondDialog.GetByLabel("Name of node 21", new() { Exact = true }).FillAsync("Second tab");

        // Act
        await firstDialog.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
        await Assertions.Expect(firstDialog).ToHaveCountAsync(0, new() { Timeout = Timeout });
        await WaitForDeviceConfigurationAsync(stored.FilePath, "20");
        await secondDialog.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
        await Assertions.Expect(secondDialog).ToHaveCountAsync(0, new() { Timeout = Timeout });

        // Assert
        var configuration = await WaitForDeviceConfigurationAsync(stored.FilePath, "21");
        var configurations = configuration.GetProperty("deviceConfigurations");
        Assert.False(configuration.GetProperty("configureLifeline").GetBoolean());
        Assert.Equal(MissingPort, configuration.GetProperty("portName").GetString());
        Assert.Equal("First tab", configurations.GetProperty("20").GetProperty("name").GetString());
        Assert.Equal("Second tab", configurations.GetProperty("21").GetProperty("name").GetString());
    }

    [Fact]
    public async Task WhenANumberIsReusedWhileItsRowIsEdited_ThenOnlyTheOtherRowIsSavedAndAMessageSaysSo()
    {
        // Arrange
        await using var stored = await _fixture.AddStoredSubjectAsync<ZWaveHub>(hub =>
        {
            hub.PortName = MissingPort;
            hub.HomeId = 0xC0FFEE01;
        });
        stored.Subject.ConnectedHomeId = 0xC0FFEE01;
        stored.Subject.NetworkNodeIds = [20, 24];
        var page = await _fixture.CreatePageAsync();
        var dialog = await OpenEditDialogAsync(page, stored.Name, 2);
        await OpenTabAsync(dialog, "Devices", DevicesTab);
        var name = dialog.GetByLabel("Name of node 24", new() { Exact = true });
        await name.FillAsync("Old");

        // The circuit handles its events in their order, so once it changed the tabs, the row has its version.
        await dialog.GetByRole(AriaRole.Tab, new() { Name = "Hub", Exact = true }).ClickAsync();
        await Assertions.Expect(dialog.Locator($"[data-testid='{DevicesTab}']")).ToBeHiddenAsync(new() { Timeout = Timeout });
        await OpenTabAsync(dialog, "Devices", DevicesTab);

        // Act: what the hub does when the stick assigns the number to a new device. Another edit keeps the version.
        Assert.True(stored.Subject.TryDeleteDeviceConfiguration(0xC0FFEE01, 24));
        await name.FillAsync("Old device");
        await dialog.GetByLabel("Name of node 20", new() { Exact = true }).FillAsync("Plug");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();

        // Assert
        await Assertions.Expect(page.Locator(".mud-snackbar-content-message").Filter(new() { HasText = "another device got the number since the row was edited: 24" })).ToBeVisibleAsync(new() { Timeout = Timeout });
        var configuration = await WaitForDeviceConfigurationAsync(stored.FilePath, "20");
        Assert.Equal("Plug", configuration.GetProperty("deviceConfigurations").GetProperty("20").GetProperty("name").GetString());
        Assert.False(configuration.GetProperty("deviceConfigurations").TryGetProperty("24", out _));
    }

    // Waits until the file of a hub has a configuration of the node, and returns the configuration of the hub.
    private async Task<JsonElement> WaitForDeviceConfigurationAsync(string path, string nodeId)
    {
        var text = await _fixture.WaitForFileTextAsync(path, written =>
        {
            try
            {
                using var document = JsonDocument.Parse(written);
                return document.RootElement.TryGetProperty("deviceConfigurations", out var configurations) && configurations.TryGetProperty(nodeId, out _);
            }
            catch (JsonException)
            {
                return false;
            }
        }, $"The hub file {path} did not get a configuration of node {nodeId}");

        using var document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }

    // The value below the label of a widget's figure.
    private static ILocator GetFigureValue(ILocator widget, string label) =>
        widget.GetByText(label, new() { Exact = true }).Locator("xpath=following-sibling::*[1]");

    [GeneratedRegex("(^| )mud-error-text( |$)")]
    private static partial Regex ErrorColor();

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
    private static async Task OpenTabAsync(ILocator dialog, string tab, string panelTestId)
    {
        await dialog.GetByRole(AriaRole.Tab, new() { Name = tab, Exact = true }).ClickAsync();
        await Assertions.Expect(dialog.Locator($"[data-testid='{panelTestId}']")).ToBeVisibleAsync(new() { Timeout = Timeout });
    }
}
