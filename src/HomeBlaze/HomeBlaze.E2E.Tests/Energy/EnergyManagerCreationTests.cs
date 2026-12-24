using System.Text.RegularExpressions;
using HomeBlaze.E2E.Tests.Infrastructure;
using Microsoft.Playwright;

namespace HomeBlaze.E2E.Tests.Energy;

/// <summary>
/// E2E test for the way of an owner from nothing to a result, as the quick start of the documentation describes it.
/// </summary>
[Collection(nameof(PlaywrightCollection))]
[Trait("Category", "Integration")]
public partial class EnergyManagerCreationTests(PlaywrightFixture fixture, EnergyDemoFixture demo) : IClassFixture<EnergyDemoFixture>
{
    [GeneratedRegex("[1-9]")]
    private static partial Regex AmountRegex();

    [GeneratedRegex("^Grid ")]
    private static partial Regex GridMeterRegex();

    [Fact]
    public async Task WhenAnEnergyManagerIsCreatedInTheDialog_ThenItSimulatesTheRecordedDays()
    {
        // Arrange
        var name = $"Energy{Guid.NewGuid():N}";
        var page = await fixture.CreatePageAsync(new() { ViewportSize = new() { Width = 1440, Height = 1000 } });
        await SubjectSetupDialogTests.OpenDialogAsync(fixture, page);
        try
        {
            // Act: the type and the name.
            await page.GetByPlaceholder("Search types").FillAsync("energy manager");
            await SubjectSetupDialogTests.PickTypeAsync(page, "energymanager");
            await page.GetByTestId("create-name-input").FillAsync(name);
            var dialog = SubjectSetupDialogTests.Dialog(page);
            var create = SubjectSetupDialogTests.CreateButton(page);

            // Act: the house. Its meter for the grid and its battery are the only ones, so they are already chosen.
            await Assertions.Expect(Field(dialog, AriaRole.Combobox, "Grid meter")).ToHaveValueAsync(GridMeterRegex());
            await Field(dialog, AriaRole.Textbox, "Size").FillAsync("10");
            await Field(dialog, AriaRole.Textbox, "Stops at").FillAsync("10");
            await Field(dialog, AriaRole.Textbox, "Charges with at most").FillAsync("5");
            await Field(dialog, AriaRole.Textbox, "Supplies at most").FillAsync("5");
            await Field(dialog, AriaRole.Combobox, "Solar power").FillAsync("PV");
            await page.GetByTestId("energy-device").Filter(new() { HasText = $"/{demo.HousePath}/ProductionMeter/" }).First.ClickAsync();

            // With the solar value, the dialog can see in the evening that it does not contain the battery, and then switches this off itself. The direction
            // of the solar value appears together with this.
            await Assertions.Expect(dialog.GetByTestId("energy-direction")).ToHaveCountAsync(3);
            await dialog.GetByRole(AriaRole.Switch, new() { Name = "The solar value contains the battery" }).SetCheckedAsync(false);

            // Act: the wallbox and the prices.
            await OpenNextSectionAsync(dialog, "Your wallboxes");
            await dialog.GetByTestId("energy-add-wallbox").ClickAsync();
            await page.GetByTestId("energy-found-wallbox").Filter(new() { HasText = "Charger left" }).ClickAsync();
            await Assertions.Expect(dialog.GetByTestId("energy-wallbox")).ToHaveCountAsync(1);
            await OpenNextSectionAsync(dialog, "Your prices");
            await Assertions.Expect(create).ToBeDisabledAsync();
            await Field(dialog, AriaRole.Textbox, "You pay for one kWh").FillAsync("0.30");
            await Field(dialog, AriaRole.Textbox, "You get for one kWh").FillAsync("0.08");
            await create.ClickAsync();
            await Assertions.Expect(dialog).ToHaveCountAsync(0);

            // Act: its page, from the menu.
            var entry = page.Locator($"#nav-drawer a[href$='pages/{name}']");
            await Assertions.Expect(entry).ToHaveTextAsync("Energy manager");
            await entry.ClickAsync();

            // Assert
            await Assertions.Expect(page.GetByTestId("energy-section-savings")).ToContainTextAsync("you would have saved");
            await Assertions.Expect(page.GetByTestId("energy-saving")).ToHaveTextAsync(AmountRegex());
        }
        finally
        {
            await fixture.DeleteStoredSubjectByNameAsync(name);
        }
    }

    // The heading takes the focus one round trip after the section is shown, which would take the text of a field that is filled meanwhile.
    private static async Task OpenNextSectionAsync(ILocator dialog, string title)
    {
        await dialog.GetByRole(AriaRole.Button, new() { Name = $"Next: {title}" }).ClickAsync();
        await Assertions.Expect(dialog.GetByRole(AriaRole.Heading, new() { Name = title, Exact = true })).ToBeFocusedAsync();
    }

    private static ILocator Field(ILocator dialog, AriaRole role, string label) => dialog.GetByRole(role, new() { Name = label, Exact = true });
}
