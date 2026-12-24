using Bunit;
using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Blazor.Tests.Testing;
using HomeBlaze.Energy.Results;
using HomeBlaze.Energy.Simulation.House;
using Namotion.Interceptor.Testing;
using static HomeBlaze.Energy.Blazor.Tests.Testing.TimelineDay;

namespace HomeBlaze.Energy.Blazor.Tests.Timelines;

public class DayTimelinesTests
{
    [Fact]
    public async Task WhenADayIsShown_ThenBothColumnsSayWhatTheyAreAndWhatTheChargingCosts()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(CreateResults());

        // Act
        var page = RenderYesterday(host);

        // Assert
        Assert.Equal(
            ["What really happened Without it: real 9% sun 22 kWh, $6.20", "With the energy manager With it: simulated 100% sun 20 kWh, $2.00"],
            page.FindAllById("energy-column").Select(column => column.Text()));
        Assert.Equal(["What really happened", "With the energy manager"], page.FindAllById("energy-timeline-column").Select(column => column.GetAttribute("aria-label")));
    }

    [Fact]
    public async Task WhenADayIsShown_ThenItsBlocksAreButtonsWithCompleteNamesInTheOrderOfTime()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(CreateResults());

        // Act
        var blocks = RenderYesterday(host).FindAllById("energy-block");

        // Assert
        Assert.All(blocks, block => Assert.Equal("BUTTON", block.TagName));
        Assert.Equal(["11 kW", "Full", "Waits", "4 kW", "Full"], blocks.Select(block => block.Text()));
        Assert.Equal(
            [
                "Charger left: Charged with 11 kW, 08:00 to 10:00, 22 kWh, mostly from the grid",
                "Charger left: Probably full, 10:00 to 18:00",
                "Charger left: Would have waited, 08:00 to 10:00",
                "Charger left: Would have charged with 4 kW, 10:00 to 15:00, 20 kWh, from the sun",
                "Charger left: Would have been full, 15:00 to 18:00"
            ],
            blocks.Select(block => block.GetAttribute("aria-label")));
    }

    [Fact]
    public async Task WhenThePowerOfABlockChanges_ThenItAlsoHasAShortTextForANarrowLane()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(Create(
            [], [Charging(10, 13, 4000m, 8000m, LoadReasonKind.OnSurplus)], [Session(10, 13, null, (10, 13))]));

        // Act
        var block = Assert.Single(RenderYesterday(host).FindAllById("energy-block"));

        // Assert: the style shows one of them.
        Assert.Equal(["4 to 8 kW", "~6 kW"], block.Children.Select(text => text.Text()));
    }

    [Fact]
    public async Task WhenABlockIsSelected_ThenItsDetailsAppearAndStayWithNewResults()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(CreateResults());
        var page = RenderYesterday(host);
        Assert.Empty(page.FindAllById("energy-details"));

        // Act
        await page.FindAllById("energy-block")[3].ClickAsync();
        EnergyPageTestHost.Publish(host.Manager, CreateResults(power: 4400m));

        // Assert: the new render comes later and from another thread.
        await page.WaitForAssertionAsync(
            () => Assert.Equal(
                "Charger left, 10:00 to 15:00 With the energy manager Would have charged with 4.4 kW, 22 kWh, $2.20 Sun 22 kWh It followed the spare solar power.",
                page.Text("energy-details")),
            TestTimeouts.Default);
        Assert.Equal("true", page.FindAllById("energy-block")[3].GetAttribute("aria-pressed"));
    }

    [Fact]
    public async Task WhenTheSelectedBlockIsSelectedAgain_ThenItsDetailsDisappear()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(CreateResults());
        var page = RenderYesterday(host);
        await page.FindAllById("energy-block")[0].ClickAsync();

        // Act
        await page.FindAllById("energy-block")[0].ClickAsync();

        // Assert
        Assert.Empty(page.FindAllById("energy-details"));
    }

    [Fact]
    public async Task WhenTheDetailsAreClosed_ThenTheFocusGoesBackToTheirBlock()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(CreateResults());
        var page = host.RenderPage("day");
        var block = page.FindAllById("energy-block")[3];
        var id = block.GetAttribute("blazor:elementReference");
        await block.ClickAsync();

        // Act
        await page.Find("[data-testid=energy-details-close]").ClickAsync();

        // Assert
        Assert.Empty(page.FindAllById("energy-details"));
        Assert.Equal(id, host.GetFocused().Id);
    }

    [Fact]
    public async Task WhenTheFollowedCarCameJustBeforeMidnight_ThenItsShortWaitIsABlockWithDetails()
    {
        // Arrange: plugged in at 23:58, so it waits for 2 min on this day.
        const double pluggedIn = 24 - 2d / 60;
        var session = Session(pluggedIn, 32, (pluggedIn, 24.5), (26, 27));
        await using var host = new EnergyPageTestHost(Create([], [Idle(pluggedIn, 24, LoadReasonKind.WaitingForSurplus)], [session]));
        var page = host.RenderPage("charging");
        host.Navigation.NavigateTo(page.Find("[data-testid=energy-session-day]").GetAttribute("href")!);
        Assert.Single(page.FindAllById("energy-block"));
        Assert.StartsWith("Charger left, 23:58", page.Text("energy-details"), StringComparison.Ordinal);

        // Act
        await page.Find("[data-testid=energy-details-close]").ClickAsync();

        // Assert
        Assert.Empty(page.FindAllById("energy-details"));
    }

    [Fact]
    public async Task WhenTheCostsAreRounded_ThenTheSavingOfTheDayIsTheirDifference()
    {
        // Arrange: 11 kWh at 0.3 per kWh and 11.06 kWh at 0.1, so 3.30 and 1.11, which differ by 2.194 before they are rounded.
        await using var host = new EnergyPageTestHost(Create(
            [Charging(8, 9, 11000m, energy: new EnergySplit(0m, 0m, 11000m))],
            [Charging(10, 12, 5530m, reason: LoadReasonKind.OnSurplus, energy: new EnergySplit(11060m, 0m, 0m))],
            [Session(8, 18, (8, 9), (10, 12))]));

        // Act
        var page = host.RenderPage("day");

        // Assert
        Assert.EndsWith("$3.30", page.FindAllById("energy-column")[0].Text(), StringComparison.Ordinal);
        Assert.EndsWith("$1.11", page.FindAllById("energy-column")[1].Text(), StringComparison.Ordinal);
        Assert.Equal("Would have saved $2.19 on this day", page.Text("energy-day-saving"));
    }

    [Fact]
    public async Task WhenACarLeftWithLess_ThenThisStandsNextToTheDayInsteadOfASaving()
    {
        // Arrange: one car left on this day and one is still there.
        var results = Create(
            [], [Charging(10, 11, 4000m, reason: LoadReasonKind.OnSurplus)], [Session(8, 18, (8, 10), (10, 11), missingEnergy: 3200m), Session(19, 40, null, null, missingEnergy: 5000m)]);
        await using var host = new EnergyPageTestHost(results);

        // Act & Assert
        Assert.Equal("Cars would have left with 3.2 kWh less on this day", RenderYesterday(host).Text("energy-day-saving"));
    }

    [Fact]
    public async Task WhenACarPausedWhileItCharged_ThenTheDetailsHaveEveryPartWithItsReason()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(Create(
            [],
            [
                Charging(10, 11, 4000m, reason: LoadReasonKind.OnSurplus),
                Idle(11, 11.25, LoadReasonKind.WaitingForSurplus),
                Charging(11.25, 12, 8000m, reason: LoadReasonKind.OnSurplus),
                Charging(12, 12.4, 4000m, reason: LoadReasonKind.KeptAtMinimum, energy: new EnergySplit(0m, 0m, 1600m)),
                Idle(12.4, 18, LoadReasonKind.WaitingForSurplus)
            ],
            [Session(10, 18, null, (10, 12.4), missingEnergy: 3200m)]));
        var page = RenderYesterday(host);

        // Act
        await page.FindAllById("energy-block")[0].ClickAsync();

        // Assert: the block shows one charging, with the reason of most of its time.
        Assert.Contains("Most of the time: It followed the spare solar power. It paused once, for 15 min.", page.Text("energy-details"), StringComparison.Ordinal);
        Assert.Equal(
            [
                "10:00 to 11:00: Would have charged with 4 kW, 4 kWh, $0.40, from the sun. It followed the spare solar power.",
                "11:00 to 11:15: Would have waited. There was not enough spare solar power for long enough.",
                "11:15 to 12:00: Would have charged with 8 kW, 6 kWh, $0.60, from the sun. It followed the spare solar power.",
                "12:00 to 12:24: Would have charged with 4 kW, 1.6 kWh, $0.48, from the grid. There was too little spare solar power, but this wallbox is set to keep charging slowly."
            ],
            page.FindAll("[data-testid=energy-details-parts][role=list] > li").Select(part => part.Text()));
    }

    [Fact]
    public async Task WhenAWaitIsTooShortForABlock_ThenTheDetailsOfTheBlockNextToItHaveIt()
    {
        // Arrange: it waits for 4 min before it charges, which has no block, and for 15 min afterwards, which is too thin for a finger.
        await using var host = new EnergyPageTestHost(Create(
            [],
            [
                Idle(10, 10 + 4d / 60, LoadReasonKind.WaitingForSurplus),
                Charging(10 + 4d / 60, 12, 5000m, reason: LoadReasonKind.OnSurplus),
                Idle(12, 12.25, LoadReasonKind.WaitingForSurplus)
            ],
            [Session(10, 12.25, null, (10 + 4d / 60, 12), missingEnergy: 3200m)]));
        var page = RenderYesterday(host);

        // Act
        await page.FindAllById("energy-block").Single(block => block.ClassList.Contains("energy-block-charging")).ClickAsync();

        // Assert
        var parts = page.FindAll("[data-testid=energy-details-parts] > li").Select(part => part.Text()).ToArray();
        Assert.Equal(["10:00 to 10:04", "10:04 to 12:00", "12:00 to 12:15"], parts.Select(part => part.Split(": ")[0]));
        Assert.Equal("10:00 to 10:04: Would have waited. There was not enough spare solar power for long enough.", parts[0]);
    }

    [Fact]
    public async Task WhenABlockIsOnlyOneStretch_ThenItsDetailsDoNotRepeatIt()
    {
        // Arrange: the car needs a moment to start, which is no waiting.
        await using var host = new EnergyPageTestHost(Create(
            [Idle(8, 8 + 1d / 60), Charging(8 + 1d / 60, 10, 11000m), Idle(10, 18)], [], [Session(8, 18, (8 + 1d / 60, 10), null)]));
        var page = RenderYesterday(host);

        // Act & Assert
        await page.FindAllById("energy-block")[0].ClickAsync();
        Assert.StartsWith("Charger left, 08:01 to 10:00", page.Text("energy-details"), StringComparison.Ordinal);
        Assert.Empty(page.FindAllById("energy-details-parts"));
    }

    [Fact]
    public async Task WhenTwoChargersHadACar_ThenEveryOneCanBeHiddenButNotBoth()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(CreateForLoads(
            new() { ["Left"] = [Charging(8, 9, 11000m)], ["Right"] = [Charging(8, 9, 5000m)] },
            new() { ["Left"] = [Charging(8, 9, 11000m, reason: LoadReasonKind.Fast)], ["Right"] = [] },
            [Session(8, 9, (8, 9), (8, 9)), Session(8, 9, (8, 9), null, loadId: "Right")]));
        var page = RenderYesterday(host);

        // Act
        var all = page.FindAllById("energy-block").Count;
        await page.FindAllById("energy-load-filter")[0].ClickAsync();
        var withoutLeft = page.FindAllById("energy-block").Select(block => block.Text()).ToArray();
        await page.FindAllById("energy-load-filter")[1].ClickAsync();
        var withoutRight = page.FindAllById("energy-block").Select(block => block.Text()).ToArray();

        // Assert
        Assert.Equal(3, all);
        Assert.Equal(["5 kW"], withoutLeft);
        Assert.Equal(["11 kW", "11 kW"], withoutRight);
    }

    [Fact]
    public async Task WhenNoCarWasPluggedIn_ThenThePageSaysSo()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(Create([], [], []));

        // Act & Assert
        Assert.Equal("No car was plugged in on this day.", RenderYesterday(host).Text("energy-timelines-empty"));
    }

    [Fact]
    public async Task WhenOnlyAHiddenChargerHadACarOnAnotherDay_ThenItIsShownThere()
    {
        // Arrange: both had a car yesterday, and only the left one the day before.
        await using var host = new EnergyPageTestHost(CreateForLoads(
            new() { ["Left"] = [Charging(-16, -15, 11000m), Charging(8, 9, 11000m)], ["Right"] = [Charging(8, 9, 5000m)] },
            new() { ["Left"] = [], ["Right"] = [] },
            [Session(-16, -15, (-16, -15), null), Session(8, 9, (8, 9), null), Session(8, 9, (8, 9), null, loadId: "Right")]));
        var page = RenderYesterday(host);
        await page.FindAllById("energy-load-filter")[0].ClickAsync();

        // Act
        await page.Find("[data-testid=energy-previous-day]").ClickAsync();
        var dayBefore = page.FindAllById("energy-block").Select(block => block.Text()).ToArray();
        await page.Find("[data-testid=energy-next-day]").ClickAsync();
        var day = page.FindAllById("energy-block").Select(block => block.Text()).ToArray();

        // Assert: the choice still applies where there is another charger.
        Assert.Equal(["11 kW"], dayBefore);
        Assert.Equal(["5 kW"], day);
    }

    [Fact]
    public async Task WhenNothingWasRecordedOnTheWholeDay_ThenThePageDoesNotSayThatThereWasNoCar()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(WithoutValues(Create([], [], []), fromHour: 0, toHour: 24));

        // Act
        var page = RenderYesterday(host);

        // Assert
        Assert.Equal("Nothing was recorded on this day.", page.Text("energy-timelines-empty"));
        Assert.Empty(page.FindAllById("energy-timelines-gap"));
    }

    [Fact]
    public async Task WhenNoCarWasPluggedInAndValuesAreMissing_ThenThePageSaysBoth()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(WithoutValues(Create([], [], []), fromHour: 6, toHour: 10));

        // Act
        var page = RenderYesterday(host);

        // Assert
        Assert.Equal("No car was plugged in while values were recorded.", page.Text("energy-timelines-empty"));
        Assert.Equal("Nothing was recorded from 06:00 to 10:00.", page.Text("energy-timelines-gap"));
    }

    [Fact]
    public async Task WhenNothingWasRecordedForHours_ThenThePageSaysSo()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(WithoutValues(CreateResults(), fromHour: 20, toHour: 24));

        // Act & Assert
        Assert.Equal("Nothing was recorded from 20:00 to 00:00, so this time is missing on both sides.", RenderYesterday(host).Text("energy-timelines-gap"));
    }

    private static IRenderedComponent<EnergyManagerPage> RenderYesterday(EnergyPageTestHost host)
    {
        var page = host.RenderPage("day");
        page.Find("[data-testid=energy-day]").Change("1");
        return page;
    }

    [Fact]
    public async Task WhenBothSidesGotTheSameEnergy_ThenTheSavingOfTheDayStandsNextToIt()
    {
        // Arrange: 11 kWh from the grid, or from the sun.
        await using var host = new EnergyPageTestHost(Create(
            [Charging(8, 9, 11000m, energy: new EnergySplit(0m, 0m, 11000m))],
            [Charging(10, 12, 5500m, reason: LoadReasonKind.OnSurplus)],
            [Session(8, 18, (8, 9), (10, 12))]));

        // Act & Assert
        Assert.Equal("Would have saved $2.20 on this day", host.RenderPage("day").Text("energy-day-saving"));
    }

    [Fact]
    public async Task WhenTheCarHasGotLessEnergySoFar_ThenTheCostsAreNotCompared()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(Create(
            [Charging(8, 9, 11000m)], [Charging(10, 11, 5500m, reason: LoadReasonKind.OnSurplus)], [Session(8, null, (8, 9), (10, 11), missingEnergy: 5500m)]));

        // Act & Assert
        Assert.Empty(host.RenderPage("day").FindAllById("energy-day-saving"));
    }

    [Fact]
    public async Task WhenADayIsChosen_ThenItIsInTheAddressAndStaysWhenAnotherTabIsOpened()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(CreateResults());
        var page = host.RenderPage("day");

        // Act
        await page.Find("[data-testid=energy-previous-day]").ClickAsync();
        var address = host.Navigation.Uri;
        await page.FindAll("[role=tab]")[1].ClickAsync();
        await page.FindAll("[role=tab]")[2].ClickAsync();

        // Assert
        Assert.EndsWith("?tab=day&day=2026-05-18", address, StringComparison.Ordinal);
        Assert.Equal(address, host.Navigation.Uri);
        Assert.Equal("Mon 18 May", page.Find("[data-testid=energy-day] option[selected]").Text());
    }

    private static SimulationComparison WithoutValues(SimulationComparison results, int fromHour, int toHour)
    {
        var profile = results.DayProfiles[1];
        var power = profile.PvPower.ToArray();
        Array.Fill(power, float.NaN, fromHour * 12, (toHour - fromHour) * 12);
        return results with { DayProfiles = results.DayProfiles.SetItem(1, profile with { PvPower = [.. power] }) };
    }

    // 22 kWh at once and mostly from the grid, or 20 kWh from the sun.
    private static SimulationComparison CreateResults(decimal power = 4000m) => Create(
        [Charging(8, 10, 11000m, energy: new EnergySplit(2000m, 0m, 20000m)), Idle(10, 18)],
        [Idle(8, 10, LoadReasonKind.WaitingForSurplus), Charging(10, 15, power, reason: LoadReasonKind.OnSurplus), Idle(15, 18, LoadReasonKind.OnSurplus)],
        [Session(8, 18, (8, 10), (10, 15))]);
}
