using System.Text.RegularExpressions;
using HomeBlaze.E2E.Tests.Infrastructure;
using Microsoft.Playwright;

namespace HomeBlaze.E2E.Tests.Energy;

/// <summary>
/// E2E tests for the page of the energy manager with the demo that ships with the application.
/// </summary>
[Collection(nameof(PlaywrightCollection))]
[Trait("Category", "Integration")]
public partial class EnergyManagerPageTests(PlaywrightFixture fixture, EnergyDemoFixture demo) : IClassFixture<EnergyDemoFixture>
{
    [GeneratedRegex("[1-9]")]
    private static partial Regex AmountRegex();

    [Fact]
    public async Task WhenTheDemoIsOpened_ThenItShowsASavingAndThatNothingIsControlled()
    {
        // Act
        var page = await fixture.OpenSubjectPageAsync(demo.ManagerPath);

        // Assert
        await Assertions.Expect(page.GetByTestId("energy-section-savings")).ToContainTextAsync("you would have saved");
        await Assertions.Expect(page.GetByTestId("energy-saving")).ToHaveTextAsync(AmountRegex());
        await Assertions.Expect(page.GetByTestId("energy-control-label")).ToContainTextAsync("Simulation, nothing is controlled");
        await Assertions.Expect(page.GetByTestId("energy-decision")).ToHaveCountAsync(2);
    }

    [Fact]
    public async Task WhenTheTabsAreClicked_ThenEachShowsItsSectionAndTheBackButtonReturns()
    {
        // Arrange
        var page = await fixture.OpenSubjectPageAsync(demo.ManagerPath);
        await Assertions.Expect(Section(page, "savings")).ToBeVisibleAsync();

        // Act & Assert: by click.
        foreach (var (tab, name, section) in new[] { ("Charging", "charging", "sessions"), ("Day", "day", "day"), ("Check", "check", "reliability") })
        {
            await page.GetByRole(AriaRole.Tab, new() { Name = tab }).ClickAsync();
            await Assertions.Expect(Section(page, section)).ToBeVisibleAsync();
            await fixture.WaitForUrlAsync(page, url => url.EndsWith($"?tab={name}", StringComparison.Ordinal));
        }

        // Act & Assert: with the back button.
        foreach (var section in new[] { "day", "sessions", "savings" })
        {
            await page.GoBackAsync();
            await Assertions.Expect(Section(page, section)).ToBeVisibleAsync();
        }
    }

    [Theory]
    [InlineData("?tab=overview", "Overview", "savings")]
    [InlineData("?tab=charging", "Charging", "sessions")]
    [InlineData("?tab=day", "Day", "day")]
    [InlineData("?tab=check", "Check", "reliability")]
    public async Task WhenALinkNamesATab_ThenThePageOpensIt(string query, string tab, string section)
    {
        // Act
        var page = await fixture.OpenSubjectPageAsync($"{demo.ManagerPath}{query}");

        // Assert
        await Assertions.Expect(Section(page, section)).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Tab, new() { Name = tab })).ToHaveAttributeAsync("aria-selected", "true");
    }

    [Fact]
    public async Task WhenTheCarsAreShown_ThenTheSunShareAndTheSessionsOfTheSampleHistoryAppear()
    {
        // Arrange
        var page = await fixture.OpenSubjectPageAsync($"{demo.ManagerPath}?tab=charging");
        await Assertions.Expect(page.GetByTestId("energy-sun-share")).ToHaveTextAsync(AmountRegex());
        await Assertions.Expect(page.GetByTestId("energy-session")).ToHaveCountAsync(10);

        // Act
        await page.GetByTestId("energy-sessions-toggle").ClickAsync();

        // Assert: two cars on 14 days, less the trips on which one of them was away.
        await Assertions.Expect(page.GetByTestId("energy-sessions-toggle")).ToHaveTextAsync("Show less");
        Assert.InRange(await page.GetByTestId("energy-session").CountAsync(), 15, 32);
    }

    [Fact]
    public async Task WhenABlockIsOpenedWithTheKeyboardOnAPhone_ThenItsDetailsAreInViewAndTheFocusGoesBack()
    {
        // Arrange
        var page = await OpenDayBeforeAsync();
        await page.SetViewportSizeAsync(390, 844);
        var block = page.GetByTestId("energy-timeline-column").Last.Locator(".energy-block-charging").First;
        await block.FocusAsync();
        await Assertions.Expect(block).ToBeFocusedAsync();

        // Act
        await page.Keyboard.PressAsync("Enter");

        // Assert
        await Assertions.Expect(page.GetByTestId("energy-details-reason")).ToBeInViewportAsync();
        await Assertions.Expect(block).ToHaveAttributeAsync("aria-pressed", "true");

        // Act
        await page.GetByTestId("energy-details-close").PressAsync("Enter");

        // Assert
        await Assertions.Expect(block).ToBeFocusedAsync();
    }

    [Fact]
    public async Task WhenABlockOfTheTimelineIsSelected_ThenItsDetailsAppearUntilTheyAreClosed()
    {
        // Arrange
        var page = await OpenDayBeforeAsync();
        var columns = page.GetByTestId("energy-timeline-column");
        await Assertions.Expect(columns).ToHaveCountAsync(2);
        var block = columns.Last.Locator(".energy-block-charging").First;
        var details = page.GetByTestId("energy-details");

        // Act
        await block.ClickAsync();

        // Assert: the energy manager always has a reason, unlike the recording.
        await Assertions.Expect(details).ToContainTextAsync("With the energy manager");
        await Assertions.Expect(details).ToContainTextAsync("kWh");
        await Assertions.Expect(page.GetByTestId("energy-details-reason")).Not.ToBeEmptyAsync();

        // Act
        await page.GetByTestId("energy-details-close").ClickAsync();

        // Assert
        await Assertions.Expect(details).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task WhenTheWidgetIsOnAPage_ThenItShowsTheSavingAndLeadsToThePage()
    {
        // Arrange
        await fixture.WriteDemoPageAsync("Scratch.md", $"---\ntitle: Scratch\n---\n\n# Scratch\n\n:: HomeBlaze.Components.Widget Path=\"/{demo.ManagerPath}\"\n::\n");

        // Act
        var page = await fixture.OpenSubjectPageAsync("Demo/Scratch.md");

        // Assert
        var widget = page.GetByTestId("energy-widget");
        await Assertions.Expect(widget).ToContainTextAsync("Would have saved");
        await Assertions.Expect(widget.GetByTestId("energy-widget-saving")).ToHaveTextAsync(AmountRegex());
        await Assertions.Expect(widget.GetByTestId("energy-control-label")).ToBeVisibleAsync();

        // Act
        await widget.GetByRole(AriaRole.Link, new() { Name = "Energy manager" }).ClickAsync();

        // Assert
        await Assertions.Expect(page.GetByTestId("energy-page")).ToBeVisibleAsync();
        await Assertions.Expect(Section(page, "savings")).ToBeVisibleAsync();
    }

    private static ILocator Section(IPage page, string name) => page.GetByTestId($"energy-section-{name}");

    [Fact]
    public async Task WhenOneFollowsTheCarsThatLeftWithLess_ThenTheDayOfAChargeIsOpenWithItsBlockAndStaysAfterAReload()
    {
        // Arrange
        var page = await fixture.OpenSubjectPageAsync(demo.ManagerPath);

        // Act: from the figure to its charges, and to all of them.
        await page.GetByTestId("energy-less-link").ClickAsync();
        await Assertions.Expect(page.GetByTestId("energy-session-missing").First).ToBeVisibleAsync();
        var count = await page.GetByTestId("energy-session").CountAsync();
        await Assertions.Expect(page.GetByTestId("energy-session-missing")).ToHaveCountAsync(count);
        await page.GetByTestId("energy-sessions-all").ClickAsync();
        await Assertions.Expect(page.GetByTestId("energy-sessions-toggle")).ToBeVisibleAsync();

        // Act: to the day of the first charge that left with less.
        await page.GetByTestId("energy-sessions-less").ClickAsync();
        await Assertions.Expect(page.GetByTestId("energy-session")).ToHaveCountAsync(count);
        await page.GetByTestId("energy-session-day").First.ClickAsync();

        // Assert
        await Assertions.Expect(page.GetByTestId("energy-details")).ToContainTextAsync("With the energy manager");
        var day = await page.GetByTestId("energy-day").Locator("option:checked").TextContentAsync();
        await page.ReloadAsync();
        await page.WaitUntilInteractiveAsync();
        await Assertions.Expect(page.GetByTestId("energy-day").Locator("option:checked")).ToHaveTextAsync(day!);
        await Assertions.Expect(page.GetByTestId("energy-details")).ToBeVisibleAsync();

        // Act & Assert: the back button.
        await page.GoBackAsync();
        await Assertions.Expect(page.GetByTestId("energy-session")).ToHaveCountAsync(count);
    }

    // The last whole day, because it does not depend on the time of the test whether a car has charged today.
    private async Task<IPage> OpenDayBeforeAsync()
    {
        var page = await fixture.OpenSubjectPageAsync($"{demo.ManagerPath}?tab=day");
        await page.GetByTestId("energy-day").SelectOptionAsync(new SelectOptionValue { Index = 1 });
        await Assertions.Expect(page.GetByTestId("energy-day").Locator("option:checked")).ToContainTextAsync("Yesterday");

        // The browser shows the choice at once, but the timeline can still be the one of today, after which there is no day.
        await Assertions.Expect(page.GetByTestId("energy-next-day")).ToBeEnabledAsync();
        return page;
    }
}
