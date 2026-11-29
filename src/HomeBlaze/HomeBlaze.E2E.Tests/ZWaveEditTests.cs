using System.Text.Json;
using HomeBlaze.E2E.Tests.Infrastructure;
using HomeBlaze.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Namotion.Devices.ZWave;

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

    private readonly PlaywrightFixture _fixture;

    public ZWaveEditTests(PlaywrightFixture fixture)
    {
        _fixture = fixture;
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
    public async Task WhenTwoTabsEditTheDevicesOfTheSameHub_ThenTheSecondSaveKeepsTheNameTheFirstSaved()
    {
        // Arrange
        await using var stored = await _fixture.AddStoredSubjectAsync<ZWaveHub>(hub => hub.PortName = MissingPort);
        stored.Subject.NetworkNodeIds = [20, 21];
        var firstPage = await _fixture.CreatePageAsync();
        var secondPage = await firstPage.Context.NewPageAsync();
        var firstDialog = await OpenEditDialogAsync(firstPage, stored.Name, 2);
        var secondDialog = await OpenEditDialogAsync(secondPage, stored.Name, 2);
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
        await panes.Last.GetByRole(AriaRole.Button, new() { Name = "Edit", Exact = true }).ClickAsync();
        var dialog = page.GetByRole(AriaRole.Dialog);
        await Assertions.Expect(dialog.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true })).ToBeVisibleAsync(new() { Timeout = Timeout });
        return dialog;
    }
}
