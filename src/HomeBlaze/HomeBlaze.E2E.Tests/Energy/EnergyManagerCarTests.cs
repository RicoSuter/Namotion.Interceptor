using HomeBlaze.E2E.Tests.Infrastructure;
using Microsoft.Playwright;

namespace HomeBlaze.E2E.Tests.Energy;

/// <summary>
/// E2E tests for the minimum level of a car, from the dialog to the results, with the demo that ships with the application.
/// </summary>
[Collection(nameof(PlaywrightCollection))]
[Trait("Category", "Integration")]
public class EnergyManagerCarTests(PlaywrightFixture fixture, EnergyDemoFixture demo) : IClassFixture<EnergyDemoFixture>
{
    [Fact]
    public async Task WhenTheOwnerChoosesAMinimumLevelForACar_ThenTheChargesShowItsLevels()
    {
        // Arrange: a phone has the least room.
        var page = await fixture.OpenSubjectPageAsync(demo.ManagerPath);
        await page.SetViewportSizeAsync(375, 812);
        await page.GetByTestId("energy-settings-icon").ClickAsync();
        var dialog = page.Locator(".mud-dialog");
        await dialog.WaitForDialogFocusAsync();
        await dialog.GetByTestId("energy-edit-sections").ClickAsync();
        await dialog.GetByTestId("energy-edit-tab-wallboxes").ClickAsync();
        var wallbox = dialog.GetByTestId("energy-wallbox").First;
        await wallbox.GetByTestId("energy-wallbox-details").Locator("summary").First.ClickAsync();

        // Act: there are two cars, so the owner chooses one, which estimates its battery.
        await wallbox.Locator("input[data-testid='energy-field-HasMinimumLevel']").CheckAsync();
        var car = wallbox.Locator("input[id$='-VehiclePath']");
        var size = wallbox.Locator("input[id$='-Capacity']");
        var distance = await GetTopAsync(size) - await GetTopAsync(car);
        await car.ClickAsync();
        await page.GetByTestId("energy-device").Filter(new() { HasText = "Small car" }).ClickAsync();
        await Assertions.Expect(size).ToHaveValueAsync("17.5");
        await Assertions.Expect(wallbox.GetByTestId("energy-car-level")).ToContainTextAsync("%");

        // Assert: the fields below the car stay in their place.
        Assert.Equal(distance, await GetTopAsync(size) - await GetTopAsync(car));

        // Act & Assert: the field stays in its place while its number is typed again.
        await size.ScrollIntoViewIfNeededAsync();
        var save = page.GetByRole(AriaRole.Button, new() { Name = "Save" });
        var places = new HashSet<float> { await GetTopAsync(size) };
        await size.FillAsync("");
        await Assertions.Expect(save).ToBeDisabledAsync();
        places.Add(await GetTopAsync(size));
        await size.FillAsync("18");
        await Assertions.Expect(save).ToBeEnabledAsync();
        places.Add(await GetTopAsync(size));
        Assert.Single(places);

        // Act
        await save.ClickAsync();
        await Assertions.Expect(dialog).ToBeHiddenAsync();
        await page.GetByRole(AriaRole.Tab, new() { Name = "Charging" }).ClickAsync();

        // Assert: the simulation starts again with the car. Not the newest charge, because after 17:30 the last car of this wallbox can be the one that another
        // test has plugged in, which has another level.
        await Assertions.Expect(page.GetByTestId("energy-session-car").Filter(new() { HasText = "Small car, 20% to " }).First).ToBeVisibleAsync(new() { Timeout = 60_000 });
    }

    private static async Task<float> GetTopAsync(ILocator field) => MathF.Round((await field.BoundingBoxAsync())!.Y);
}
