using HomeBlaze.E2E.Tests.Infrastructure;
using HomeBlaze.Energy;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Site;
using Microsoft.Playwright;

namespace HomeBlaze.E2E.Tests.Energy;

/// <summary>
/// E2E tests for what only a browser shows of the dialog of the energy manager: where it scrolls and what stays in its place.
/// </summary>
[Collection(nameof(PlaywrightCollection))]
[Trait("Category", "Integration")]
public class EnergyManagerDialogTests(PlaywrightFixture fixture)
{
    // The list of the sections is outside of the settings, so nothing around them may move.
    private const string ScrolledAncestors = """
        settings => {
            const scrolled = [];
            for (let element = settings.parentElement; element; element = element.parentElement) {
                if (element.scrollTop !== 0) {
                    scrolled.push(`${element.className}: ${element.scrollTop}`);
                }
            }

            return scrolled;
        }
        """;

    private const string PlaceOfSettings = """
        settings => {
            const place = element => {
                const box = element.getBoundingClientRect();
                return [box.left, box.top, box.right, box.bottom].map(Math.round).join(' ');
            };
            const section = settings.querySelector(':scope > section:not([hidden])').getBoundingClientRect();
            const navigation = settings.parentElement.firstElementChild;
            return `${place(settings.closest('.mud-dialog'))}, ${place(navigation)}, ${place(settings)}, ${Math.round(section.left)} ${Math.round(section.right)}`;
        }
        """;

    [Theory]
    [InlineData(BrowserName.Chromium, 375, 667)]
    [InlineData(BrowserName.Chromium, 375, 812)]
    [WebKitData(375, 667)]
    [WebKitData(375, 812)]
    public async Task WhenAMissingSettingIsOpenedOnAPhone_ThenOnlyTheSettingsScroll(BrowserName browser, int width, int height)
    {
        // Arrange: a meter shows what it does now, with a hidden text for screen readers.
        var (name, manager) = await fixture.AddSubjectToRootAsync<EnergyManager>();
        manager.Site = new EnergySite
        {
            GridMeters = [new PowerMeterReference { Path = "/Gone/Power" }],
            ProductionMeters = [new PowerMeterReference { Path = "/Gone/SolarPower" }],
            Batteries = [new BatteryReference { PowerPath = "/Gone/BatteryPower", LevelPath = "/Gone/BatteryLevel" }]
        };
        try
        {
            var page = await fixture.OpenSubjectPageAsync(name, browser);
            await page.SetViewportSizeAsync(width, height);
            await page.GetByTestId("energy-settings-icon").ClickAsync();
            var dialog = page.Locator(".mud-dialog");
            await dialog.WaitForDialogFocusAsync();

            // Act: the last number of the battery is far below what is visible.
            await dialog.GetByTestId("energy-edit-more-problems").ClickAsync();
            await dialog.GetByTestId("energy-edit-problem").Filter(new() { HasText = "House battery: supplies" }).ClickAsync();
            var field = dialog.Locator("input[id$='-MaximumDischargePower']");
            await Assertions.Expect(field).ToBeFocusedAsync();

            // Assert
            Assert.Empty(await dialog.Locator(".energy-editor-content").EvaluateAsync<string[]>(ScrolledAncestors));
            await Assertions.Expect(field).ToBeInViewportAsync();
        }
        finally
        {
            fixture.RemoveSubjectFromRoot(name, manager);
        }
    }

    [Theory]
    [InlineData(BrowserName.Chromium, 1280, 800)]
    [InlineData(BrowserName.Chromium, 375, 812)]
    [WebKitData(1280, 800)]
    [WebKitData(375, 812)]
    public async Task WhenTheSectionsAreOpenedOneAfterTheOther_ThenNothingAroundTheSettingsMoves(BrowserName browser, int width, int height)
    {
        // Arrange
        var (name, manager) = await fixture.AddSubjectToRootAsync<EnergyManager>();
        manager.Tariff.ImportPrice = 0.3m;
        manager.Tariff.Periods = [new TariffPeriodConfiguration { FromMonth = 12, ToMonth = 2, ToDay = 29 }];
        try
        {
            var page = await fixture.OpenSubjectPageAsync(name, browser);
            await page.SetViewportSizeAsync(width, height);
            await page.Locator("[data-testid=energy-settings-icon]:visible, [data-testid=energy-settings]:visible").ClickAsync();
            var dialog = page.Locator(".mud-dialog");
            await dialog.WaitForDialogFocusAsync();

            // Act
            var places = await GetPlacesOfSectionsAsync(dialog);

            // Assert: also the right edge of what is in the settings.
            Assert.Single(places);
        }
        finally
        {
            fixture.RemoveSubjectFromRoot(name, manager);
        }
    }

    [Theory]
    [InlineData(BrowserName.Chromium, 1440, 900)]
    [InlineData(BrowserName.Chromium, 375, 667)]
    [WebKitData(1440, 900)]
    [WebKitData(375, 667)]
    public async Task WhenTheSectionsAreOpenedWhileCreating_ThenNothingAroundTheSettingsMoves(BrowserName browser, int width, int height)
    {
        // Arrange
        var page = await fixture.CreatePageAsync(browser: browser);
        var dialog = await OpenCreateDialogAsync(page, width, height);

        // Act
        var places = await GetPlacesOfSectionsAsync(dialog);

        // Assert
        Assert.Single(places);
    }

    [Theory]
    [InlineData(BrowserName.Chromium, 1280, 800)]
    [InlineData(BrowserName.Chromium, 375, 667)]
    [WebKitData(1280, 800)]
    [WebKitData(375, 667)]
    public async Task WhenASettingIsEditedAndOthersGetAProblem_ThenItsFieldStaysInItsPlace(BrowserName browser, int width, int height)
    {
        // Arrange: changing the first day of summer makes it overlap with spring, whose closed line is above.
        var (name, manager) = await fixture.AddSubjectToRootAsync<EnergyManager>();
        (manager.Tariff.ImportPrice, manager.Tariff.ExportPrice) = (0.3m, 0.1m);
        manager.Tariff.Periods =
        [
            new TariffPeriodConfiguration { Name = "Spring", FromMonth = 3, ToMonth = 5, ToDay = 31, Windows = [CreateNight()] },
            new TariffPeriodConfiguration { Name = "Summer", FromMonth = 6, ToMonth = 8, ToDay = 31, Windows = [CreateNight()] }
        ];
        try
        {
            var page = await fixture.OpenSubjectPageAsync(name, browser);
            await page.SetViewportSizeAsync(width, height);
            await page.Locator("[data-testid=energy-settings-icon]:visible, [data-testid=energy-settings]:visible").ClickAsync();
            var dialog = page.Locator(".mud-dialog");
            await dialog.WaitForDialogFocusAsync();
            await OpenSectionAsync(dialog, "prices");
            var problem = dialog.GetByTestId("energy-edit-problems");
            var periods = dialog.GetByTestId("energy-period");
            await periods.Nth(1).GetByTestId("energy-part-toggle").ClickAsync();

            // Act & Assert: a day that is in the other period.
            var day = periods.Nth(1).Locator("input[id$='-FromDay']");
            var month = periods.Nth(1).Locator(".mud-select:has(input[id$='-FromMonth'])").First;
            await day.ScrollIntoViewIfNeededAsync();
            var places = new List<float> { await GetTopAsync(day) };
            await month.ClickAsync();
            await page.Locator(".mud-popover-open .mud-list-item").Nth(4).ClickAsync();
            await Assertions.Expect(problem).ToContainTextAsync("Spring");
            places.Add(await GetTopAsync(day));
            await Assertions.Expect(periods.Nth(0).GetByTestId("energy-part-content")).ToBeHiddenAsync();
            AssertSamePlace(places);

            // Act & Assert: the other period is open too, as after adding two of them, and says the problem above the field.
            await periods.Nth(0).GetByTestId("energy-part-toggle").ClickAsync();
            var mistake = periods.Nth(0).GetByText("This day is already in", new() { Exact = false });
            await Assertions.Expect(mistake).ToBeVisibleAsync();
            await day.ScrollIntoViewIfNeededAsync();
            places = [await GetTopAsync(day)];
            foreach (var isMistake in new[] { false, true })
            {
                await month.ClickAsync();
                await page.Locator(".mud-popover-open .mud-list-item").Nth(isMistake ? 4 : 5).ClickAsync();
                await Assertions.Expect(mistake).ToHaveCountAsync(isMistake ? 1 : 0);
                places.Add(await GetTopAsync(day));
            }

            AssertSamePlace(places);

            // Act & Assert: a price that is cleared and typed again.
            var price = dialog.GetByTestId("energy-rest-of-year").Locator("input[id$='-ImportPrice']").First;
            await dialog.GetByTestId("energy-rest-of-year").GetByTestId("energy-part-toggle").ClickAsync();
            await Assertions.Expect(price).ToBeVisibleAsync();
            await price.ScrollIntoViewIfNeededAsync();
            await price.FocusAsync();
            places = [await GetTopAsync(price)];
            var problems = await problem.InnerTextAsync();
            await price.FillAsync("");
            await Assertions.Expect(problem).Not.ToHaveTextAsync(problems, new() { UseInnerText = true });
            places.Add(await GetTopAsync(price));
            await price.FillAsync("0.4");
            await Assertions.Expect(problem).ToHaveTextAsync(problems, new() { UseInnerText = true });
            places.Add(await GetTopAsync(price));
            AssertSamePlace(places);
        }
        finally
        {
            fixture.RemoveSubjectFromRoot(name, manager);
        }
    }

    [Theory]
    [InlineData(BrowserName.Chromium, 1280, 800)]
    [InlineData(BrowserName.Chromium, 375, 667)]
    [WebKitData(1280, 800)]
    [WebKitData(375, 667)]
    public async Task WhenTheSettingsThatWereChangedElsewhereAreLoaded_ThenAnEditedFieldStillStaysInItsPlace(BrowserName browser, int width, int height)
    {
        // Arrange: loading them replaces everything in the dialog.
        var (name, manager) = await fixture.AddSubjectToRootAsync<EnergyManager>();
        manager.Tariff = CreateTariff(importPrice: 0.3m);
        try
        {
            var page = await fixture.OpenSubjectPageAsync(name, browser);
            await page.SetViewportSizeAsync(width, height);
            await page.Locator("[data-testid=energy-settings-icon]:visible, [data-testid=energy-settings]:visible").ClickAsync();
            var dialog = page.Locator(".mud-dialog");
            await dialog.WaitForDialogFocusAsync();
            await OpenSectionAsync(dialog, "prices");
            manager.Tariff = CreateTariff(importPrice: 0.4m);
            await dialog.GetByTestId("energy-edit-reload").ClickAsync();
            await Assertions.Expect(dialog.GetByTestId("energy-edit-reload")).ToHaveCountAsync(0);
            var periods = dialog.GetByTestId("energy-period");
            foreach (var index in new[] { 0, 1 })
            {
                await periods.Nth(index).GetByTestId("energy-part-toggle").ClickAsync();
                await Assertions.Expect(periods.Nth(index).GetByTestId("energy-part-content")).ToBeVisibleAsync();
            }

            var day = periods.Nth(1).Locator("input[id$='-ToDay']");
            var mistake = periods.Nth(0).GetByText("This day is already in", new() { Exact = false });
            await day.ScrollIntoViewIfNeededAsync();
            await day.FocusAsync();
            var places = new List<float> { await GetTopAsync(day) };

            // Act: the last day of the second period makes a difference to the open one above it.
            await day.FillAsync("2");
            await Assertions.Expect(mistake).ToHaveCountAsync(1);
            places.Add(await GetTopAsync(day));
            await day.FillAsync("1");
            await Assertions.Expect(mistake).ToHaveCountAsync(0);
            places.Add(await GetTopAsync(day));

            // Assert
            AssertSamePlace(places);
        }
        finally
        {
            fixture.RemoveSubjectFromRoot(name, manager);
        }

        static TariffConfiguration CreateTariff(decimal importPrice) => new()
        {
            ImportPrice = importPrice,
            ExportPrice = 0.1m,
            Periods =
            [
                new TariffPeriodConfiguration { Name = "Spring", FromMonth = 3, FromDay = 2, ToMonth = 5, ToDay = 31, Windows = [CreateNight()] },
                new TariffPeriodConfiguration { Name = "The rest", FromMonth = 6, ToMonth = 3, ToDay = 1, Windows = [CreateNight()] }
            ]
        };
    }

    [Theory]
    [InlineData(BrowserName.Chromium)]
    [WebKitData]
    public async Task WhenAPhoneIsTurnedWhileAFieldIsEdited_ThenTheNextEditDoesNotMoveIt(BrowserName browser)
    {
        // Arrange: more fits next to each other afterwards, so the field is at another place in the settings.
        var page = await fixture.CreatePageAsync(browser: browser);
        var dialog = await OpenCreateDialogAsync(page, width: 375, height: 812);
        await OpenSectionAsync(dialog, "waitingtimes");
        var field = dialog.Locator("[data-testid=energy-edit-waitingtimes] input[id$='-MinimumOnTime']");
        await field.FocusAsync();
        await page.SetViewportSizeAsync(812, 600);
        await Assertions.Expect(dialog.GetByTestId("energy-edit-sections")).ToBeHiddenAsync();
        await field.ScrollIntoViewIfNeededAsync();
        var places = new List<float> { await GetTopAsync(field) };

        // Act
        await field.FillAsync("7");
        await Assertions.Expect(field).ToHaveValueAsync("7");
        await field.FillAsync("a");
        await Assertions.Expect(dialog.GetByText("This is no number.", new() { Exact = false })).ToBeVisibleAsync();
        places.Add(await GetTopAsync(field));

        // Assert
        AssertSamePlace(places);
    }

    [Theory]
    [InlineData(BrowserName.Chromium, 1280, 800)]
    [InlineData(BrowserName.Chromium, 375, 667)]
    [WebKitData(1280, 800)]
    [WebKitData(375, 667)]
    public async Task WhenTheLastFieldOfASectionHasAShorterTextBelowIt_ThenItStaysInItsPlace(BrowserName browser, int width, int height)
    {
        // Arrange
        var page = await fixture.CreatePageAsync(browser: browser);
        var dialog = await OpenCreateDialogAsync(page, width, height);
        await OpenSectionAsync(dialog, "waitingtimes");
        var field = dialog.Locator("[data-testid=energy-edit-waitingtimes] input[id$='-ChangeInterval']");
        await dialog.Locator(".energy-editor-content").EvaluateAsync("settings => settings.scrollTop = settings.scrollHeight");
        await field.FocusAsync();
        var places = new List<float> { await GetTopAsync(field) };

        // Act: the mistake needs less room than the help.
        await field.FillAsync("a");
        await Assertions.Expect(dialog.GetByText("This is no number.", new() { Exact = false })).ToBeVisibleAsync();
        places.Add(await GetTopAsync(field));
        await field.FillAsync("5");
        await Assertions.Expect(dialog.GetByText("This is no number.", new() { Exact = false })).ToHaveCountAsync(0);
        places.Add(await GetTopAsync(field));

        // Assert
        AssertSamePlace(places);
    }

    [Theory]
    [InlineData(BrowserName.Chromium)]
    [WebKitData]
    public async Task WhenAListIsOpenWhileCreating_ThenEscapeClosesItAndKeepsWhatWasEntered(BrowserName browser)
    {
        // Arrange
        var page = await fixture.CreatePageAsync(browser: browser);
        var dialog = await OpenCreateDialogAsync(page, width: 375, height: 812);
        await OpenSectionAsync(dialog, "prices");
        var price = dialog.Locator("input[id$='-ImportPrice']").First;
        await price.FillAsync("0.31");

        // Act & Assert: the list of the problems, of the sections and of a field.
        foreach (var (button, content) in new[] { ("energy-edit-more-problems", "energy-edit-problem-list"), ("energy-edit-sections", "energy-edit-tab-cables") })
        {
            await dialog.GetByTestId(button).ClickAsync();
            await Assertions.Expect(dialog.GetByTestId(content)).ToBeVisibleAsync();
            await page.Keyboard.PressAsync("Escape");
            await Assertions.Expect(dialog.GetByTestId(content)).ToBeHiddenAsync();
            await Assertions.Expect(dialog.GetByTestId(button)).ToBeFocusedAsync();
        }

        await OpenSectionAsync(dialog, "house");
        await dialog.GetByTestId("energy-edit-house").Locator("input[id$='-Path']").First.ClickAsync();
        await Assertions.Expect(page.Locator(".mud-popover-open")).ToBeVisibleAsync();
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(page.Locator(".mud-popover-open")).ToBeHiddenAsync();
        await OpenSectionAsync(dialog, "prices");
        await Assertions.Expect(price).ToHaveValueAsync("0.31");
    }

    [Theory]
    [InlineData(BrowserName.Chromium)]
    [WebKitData]
    public async Task WhenTheListOfTheSectionsIsOpenOnAPhone_ThenEscapeClosesItAndNotTheDialog(BrowserName browser)
    {
        // Arrange
        var (name, manager) = await fixture.AddSubjectToRootAsync<EnergyManager>();
        manager.Tariff.ImportPrice = 0.3m;
        try
        {
            var page = await fixture.OpenSubjectPageAsync(name, browser);
            await page.SetViewportSizeAsync(375, 812);
            await page.GetByTestId("energy-settings-icon").ClickAsync();
            var dialog = page.Locator(".mud-dialog");
            await dialog.WaitForDialogFocusAsync();
            var menu = dialog.GetByTestId("energy-edit-sections");
            var prices = dialog.GetByTestId("energy-edit-tab-prices");

            // Act
            await menu.ClickAsync();
            await Assertions.Expect(prices).ToBeVisibleAsync();
            await page.Keyboard.PressAsync("Tab");
            await page.Keyboard.PressAsync("Escape");

            // Assert
            await Assertions.Expect(prices).ToBeHiddenAsync();
            await Assertions.Expect(menu).ToBeFocusedAsync();

            // Act: a tap on something else.
            await menu.ClickAsync();
            await Assertions.Expect(prices).ToBeVisibleAsync();
            await dialog.Locator(".mud-dialog-title").ClickAsync();

            // Assert
            await Assertions.Expect(prices).ToBeHiddenAsync();
        }
        finally
        {
            fixture.RemoveSubjectFromRoot(name, manager);
        }
    }

    private static TariffWindowConfiguration CreateNight() => new() { From = new TimeOnly(22, 0), To = new TimeOnly(6, 0), ImportPrice = 0.2m };

    private static async Task<float> GetTopAsync(ILocator field) => (await field.BoundingBoxAsync())!.Y;

    // A browser scrolls by whole pixels of the screen only.
    private static void AssertSamePlace(List<float> places) =>
        Assert.True(places.Max() - places.Min() <= 1f, $"The field was at {string.Join(", ", places)}.");

    private static async Task<HashSet<string>> GetPlacesOfSectionsAsync(ILocator dialog)
    {
        var places = new HashSet<string>();
        foreach (var section in new[] { "house", "wallboxes", "prices", "cables", "waitingtimes", "general" })
        {
            await OpenSectionAsync(dialog, section);
            places.Add(await dialog.Locator(".energy-editor-content").EvaluateAsync<string>(PlaceOfSettings));
        }

        return places;
    }

    // The button that creates something is easier to reach in a wide window.
    private async Task<ILocator> OpenCreateDialogAsync(IPage page, int width, int height)
    {
        await SubjectSetupDialogTests.OpenDialogAsync(fixture, page);
        await page.GetByPlaceholder("Search types").FillAsync("energy manager");
        await SubjectSetupDialogTests.PickTypeAsync(page, "energymanager");
        await Assertions.Expect(page.GetByTestId("energy-edit-house")).ToBeVisibleAsync();
        await page.SetViewportSizeAsync(width, height);
        return page.Locator(".mud-dialog");
    }

    private static async Task OpenSectionAsync(ILocator dialog, string section)
    {
        var menu = dialog.GetByTestId("energy-edit-sections");
        if (await menu.IsVisibleAsync())
        {
            await menu.ClickAsync();
        }

        await dialog.GetByTestId($"energy-edit-tab-{section}").ClickAsync();
        await Assertions.Expect(dialog.GetByTestId($"energy-edit-{section}")).ToBeVisibleAsync();
    }
}
