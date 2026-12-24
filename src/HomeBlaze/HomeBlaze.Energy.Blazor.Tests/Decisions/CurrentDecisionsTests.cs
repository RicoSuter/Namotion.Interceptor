using Bunit;
using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Blazor.Tests.Testing;
using HomeBlaze.Energy.Results;
using Namotion.Interceptor.Testing;

namespace HomeBlaze.Energy.Blazor.Tests.Decisions;

public class CurrentDecisionsTests
{
    [Theory]
    [InlineData(LoadReasonKind.OnSurplus, 5520, null, "Would charge at 5.5 kW There is enough spare solar power.")]
    [InlineData(LoadReasonKind.DrawsLess, 1800, null, "Would charge at 1.8 kW The car would take less than it could get, for example because it is nearly full.")]
    [InlineData(LoadReasonKind.WaitingForSurplus, 0, null, "Would wait There is not enough spare solar power.")]
    [InlineData(LoadReasonKind.StartingSoon, 0, 240, "Would wait Would start at 14:04 if the sun stays.")]
    [InlineData(LoadReasonKind.StoppingSoon, 4140, 290, "Would charge at 4.1 kW There is too little spare solar power at the moment. The car would keep charging for now.")]
    [InlineData(LoadReasonKind.StoppingSoon, 4140, 240, "Would charge at 4.1 kW There is too little spare solar power. Would stop at 14:04 unless the sun comes back.")]
    [InlineData(LoadReasonKind.StoppingSoon, 4140, 120, "Would charge at 4.1 kW There was too little spare solar power. It was to stop at 14:02 unless the sun came back.")]
    [InlineData(LoadReasonKind.SwitchedOff, 0, null, "Would stay off Charging is switched off in the settings.")]
    [InlineData(LoadReasonKind.DrawsLess, 0, null, "Would take no power The car would take less than it could get, for example because it is nearly full.")]
    public async Task WhenTheManagerHasDecided_ThenThePageSaysWhatTheCarWouldDoAndWhy(
        LoadReasonKind reason, int power, int? secondsLeft, string expected)
    {
        // Arrange
        await using var host = new EnergyPageTestHost(WithCar(TestResults.Session(isOpen: true, missingEnergy: 3200m, daysAgo: 0)));
        host.Decide(reason, power, secondsLeft is { } seconds ? TestResults.Now.AddSeconds(seconds) : null);

        // Act
        var page = host.RenderPage();

        // Assert
        Assert.Equal($"Charger left Really Probably full since 09:15 With the energy manager {expected}", page.Text("energy-decision"));
        Assert.Equal("as of 14:00", page.Text("energy-decisions-time"));
    }

    [Fact]
    public async Task WhenTheEndPassesWithoutNewResults_ThenTheSentenceDoesNotAnnounceItAnymore()
    {
        // Arrange: it is 14:03, the results are from 14:00.
        await using var host = new EnergyPageTestHost(TestResults.Create());
        host.Decide(LoadReasonKind.StoppingSoon, 4140m, TestResults.Now.AddMinutes(4));
        var page = host.RenderPage();

        // Act
        host.Time.Advance(TimeSpan.FromMinutes(1));

        // Assert
        await page.WaitForAssertionAsync(
            () => Assert.Contains("It was to stop at 14:04", page.Text("energy-decision"), StringComparison.Ordinal), TestTimeouts.Default);
    }

    [Theory]
    [InlineData(LoadReasonKind.DrawsLess)]
    [InlineData(LoadReasonKind.WaitingForSurplus)]
    [InlineData(LoadReasonKind.Normal)]
    public async Task WhenTheCarHasAllItsEnergy_ThenItIsFullAndDoesNotWaitForTheSun(LoadReasonKind reason)
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create() with { Sessions = [TestResults.Session(), TestResults.Session(isOpen: true, daysAgo: 0)] });
        host.Decide(reason);

        // Act
        var page = host.RenderPage();

        // Assert
        Assert.Equal(
            "Charger left Really Probably full since 09:15 With the energy manager Would be full With the energy manager, the car would already have all the energy that it probably needs.",
            page.Text("energy-decision"));
    }

    [Fact]
    public async Task WhenTheCarStillNeedsEnergy_ThenItWouldWaitNextToTheOneThatIsReallyFull()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(WithCar(TestResults.Session(isOpen: true, missingEnergy: 3200m, daysAgo: 0)));
        host.Decide(LoadReasonKind.WaitingForSurplus);

        // Act
        var (page, widget) = (host.RenderPage(), host.RenderWidget());

        // Assert
        Assert.Equal(["Wallbox", "Really", "With the energy manager"], page.FindAll("[data-testid=energy-decisions] thead th").Select(header => header.Text()));
        Assert.Equal(
            "Charger left Really Probably full since 09:15 With the energy manager Would wait There is not enough spare solar power.", page.Text("energy-decision"));
        Assert.Equal(page.Text("energy-decision"), widget.Text("energy-decision"));
        Assert.Equal("As of 14:00", widget.Text("energy-decisions-time"));
    }

    [Fact]
    public async Task WhenNoCarIsPluggedIn_ThenThisIsSaidOnlyOnce()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(WithCar(TestResults.Session()));
        host.Decide(LoadReasonKind.NotReady);

        // Act & Assert
        Assert.Equal("Charger left No car is plugged in.", host.RenderPage().Text("energy-decision"));
        Assert.Equal("Charger left No car is plugged in.", host.RenderWidget().Text("energy-decision"));
    }

    [Theory]
    [InlineData(null, null, "Not charging plugged in since 08:00")]
    [InlineData(9d, null, "Charging since 09:00")]
    [InlineData(9d, 13.75, "Not charging since 13:45")]
    [InlineData(9d, 13.5, "Probably full since 13:30")]
    public async Task WhenACarIsPluggedIn_ThenThePageSaysWhatItReallyDoes(double? started, double? ended, string expected)
    {
        // Arrange: today until 14:00.
        (double From, double? To)? charging = started is { } from ? (24 + from, 24 + ended) : null;
        await using var host = new EnergyPageTestHost(WithCar(TimelineDay.Session(32, null, charging, null, missingEnergy: 5000m)));
        host.Decide(LoadReasonKind.WaitingForSurplus);

        // Act & Assert
        Assert.StartsWith($"Charger left Really {expected} With the energy manager", host.RenderPage().Text("energy-decision"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenALoadWasJustAdded_ThenItHasNoResultYet()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create());

        // Act & Assert
        Assert.Equal("Charger left With the energy manager No result yet", host.RenderPage().Text("energy-decision"));
    }

    [Fact]
    public async Task WhenTheDecisionChanges_ThenThePageShowsIt()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create());
        host.Decide(LoadReasonKind.WaitingForSurplus);
        var page = host.RenderPage();

        // Act
        host.Decide(LoadReasonKind.OnSurplus, 4140m);

        // Assert
        await page.WaitForAssertionAsync(() => Assert.Contains("Would charge at 4.1 kW", page.Text("energy-decision"), StringComparison.Ordinal), TestTimeouts.Default);
    }

    [Theory]
    [InlineData(null, "Not charging plugged in since before 08:00")]
    [InlineData(32d, "Charging since before 08:00")]
    [InlineData(33d, "Charging since 09:00")]
    public async Task WhenTheCarWasAlreadyThereAtTheStart_ThenNobodyKnowsSinceWhen(double? started, string expected)
    {
        // Arrange: the recording begins today at 08:00.
        (double From, double? To)? charging = started is { } from ? (from, null) : null;
        await using var host = new EnergyPageTestHost(
            WithCar(TimelineDay.Session(32, null, charging, null, missingEnergy: 5000m)) with { From = TimelineDay.At(32) });
        host.Decide(LoadReasonKind.WaitingForSurplus);

        // Act
        var (page, widget) = (host.RenderPage().Text("energy-decision"), host.RenderWidget().Text("energy-decision"));

        // Assert
        Assert.StartsWith($"Charger left Really {expected} With the energy manager", page, StringComparison.Ordinal);
        Assert.Equal(page, widget);
    }

    private static SimulationComparison WithCar(SessionResult session) => TestResults.Create() with { Sessions = [session] };
}
