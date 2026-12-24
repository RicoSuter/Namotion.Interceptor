using Bunit;
using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Blazor.Tests.Testing;
using HomeBlaze.Energy.Results;
using HomeBlaze.Energy.Simulation.House;
using Namotion.Interceptor.Testing;
using static HomeBlaze.Energy.Blazor.Tests.Testing.TimelineDay;

namespace HomeBlaze.Energy.Blazor.Tests.Sessions;

public class SessionComparisonTests
{
    [Fact]
    public async Task WhenCarsWerePluggedIn_ThenTheNewestIsFirstAndBothVariantsAreShown()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create() with
        {
            Sessions = [TestResults.Session(daysAgo: 2), TestResults.Session(daysAgo: 1)]
        });

        // Act
        var page = host.RenderPage("charging");

        // Assert
        Assert.StartsWith("Yesterday, Tue 19 May Charger left, 08:15 to 17:30", page.FindAllById("energy-session")[0].Text(), StringComparison.Ordinal);
        Assert.StartsWith("Mon 18 May Charger left, 08:15 to 17:30", page.FindAllById("energy-session")[1].Text(), StringComparison.Ordinal);
        Assert.Equal("Real: 10 kWh, 08:15 to 09:15 $2.40 sun 2 kWh, battery 1 kWh, grid 7 kWh", page.Text("energy-session-real"));
        Assert.Equal("Simulated: 10 kWh, 10:15 to 13:15 $0.80 sun 10 kWh", page.Text("energy-session-managed"));
        Assert.Equal("Saved $1.60", page.Text("energy-session-saved"));
        Assert.Equal(["Charge Sun Battery Grid", "What really happened", "With the energy manager", "Saved", "Day"], page.FindAll("[data-testid=energy-sessions] thead th").Select(header => header.Text()));
        Assert.Equal("Never", page.Text("energy-less"));
        Assert.Empty(page.FindAllById("energy-session-missing"));
    }

    [Fact]
    public async Task WhenACarWouldHaveLeftWithLessEnergy_ThenThereIsAWarning()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create() with
        {
            Sessions = [TestResults.Session(daysAgo: 2), TestResults.Session(missingEnergy: 3200m)]
        });

        // Act
        var page = host.RenderPage("charging");

        // Assert
        Assert.Equal("Would have left with 3.2 kWh less", page.Text("energy-session-missing"));
        Assert.Equal(("1 of 2 times", "3.2 kWh in total"), (page.Text("energy-less"), page.Text("energy-less-note")));
        Assert.Equal(["–", "$1.60"], page.FindAllById("energy-session-saved").Select(cell => cell.Text().Replace("Saved ", string.Empty, StringComparison.Ordinal)));
    }

    [Fact]
    public async Task WhenACarIsStillPluggedIn_ThenMissingEnergyIsNoWarning()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create() with { Sessions = [TestResults.Session(isOpen: true, missingEnergy: 3200m)] });

        // Act
        var page = host.RenderPage("charging");

        // Assert
        Assert.Contains("Charger left, plugged in since 08:15", page.Text("energy-session"), StringComparison.Ordinal);
        Assert.Equal("About 3.2 kWh would still be to come", page.Text("energy-session-open"));
        Assert.Equal("Saved –", page.Text("energy-session-saved"));
        Assert.Empty(page.FindAllById("energy-session-missing"));
        Assert.Empty(page.FindAllById("energy-less"));
    }

    [Fact]
    public async Task WhenTheLevelsAreKnown_ThenTheyStandAtTheCharge()
    {
        // Arrange: the third car was never known, and it is not clear which one the fourth was.
        await using var host = new EnergyPageTestHost(TestResults.Create() with
        {
            Sessions =
            [
                TestResults.Session(daysAgo: 4) with { Vehicle = new SessionVehicle(null, null, null) },
                TestResults.Session(daysAgo: 3) with { Vehicle = new SessionVehicle("Family car", null, 0.3m) },
                WithLevels(TestResults.Session(missingEnergy: 3200m, daysAgo: 2), atPlugIn: 0.2m, real: 0.64m, withManager: 0.58m),
                WithLevels(TestResults.Session(isOpen: true, missingEnergy: 3200m), atPlugIn: 0.2m, real: 0.64m, withManager: 0.35m)
            ]
        });

        // Act
        var page = host.RenderPage("charging");

        // Assert
        Assert.Equal(["Small car, 20% to about 64%", "Small car, 20% to about 64%", "Family car"], page.FindAllById("energy-session-car").Select(car => car.Text()));
        Assert.Equal("About 3.2 kWh would still be to come, at about 35% now", page.Text("energy-session-open"));
        Assert.Equal("Would have left with 3.2 kWh less, at about 58%", page.Text("energy-session-missing"));
        Assert.Equal(
            "The level of the car is known in 2 of 4 charges. In the others the energy manager does what you chose for an unknown level.",
            page.Text("energy-session-levels"));
        Assert.Empty(page.FindAllById("energy-session-below"));
    }

    [Theory]
    [InlineData(0.4, "Would have left below the 30% that it should always have")]
    [InlineData(0.25, "It also really left below the 30% that it should always have")]
    public async Task WhenACarLeftBelowItsMinimum_ThenTheChargeSaysWhetherItReallyDid(double realLevel, string expected)
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create() with
        {
            Sessions = [WithLevels(TestResults.Session(), atPlugIn: 0.2m, (decimal)realLevel, withManager: 0.25m)]
        });

        // Act
        var page = host.RenderPage("charging");

        // Assert
        Assert.Equal(expected, page.Text("energy-session-below"));
        Assert.Empty(page.FindAllById("energy-session-levels"));
    }

    [Fact]
    public async Task WhenNoCarIsSetUp_ThenNothingIsSaidAboutLevels()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create() with { Sessions = [TestResults.Session()] });

        // Act
        var page = host.RenderPage("charging");

        // Assert
        Assert.Empty(page.FindAllById("energy-session-car"));
        Assert.Empty(page.FindAllById("energy-session-levels"));
    }

    [Fact]
    public async Task WhenARecordingIsIncomplete_ThenTheSessionIsMarked()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create() with { Sessions = [TestResults.Session(coveredShare: 0.6m)] });

        // Act
        var page = host.RenderPage("charging");

        // Assert
        Assert.Equal("Only 60% recorded, so the energy is too low on both sides", page.Text("energy-session-incomplete"));
    }

    [Fact]
    public async Task WhenCarsDidNotChargeOrWerePluggedInBeforeTheStart_ThenTheyDoNotCount()
    {
        // Arrange
        var results = TestResults.Create();
        await using var host = new EnergyPageTestHost(results with
        {
            Sessions =
            [
                TestResults.Session(missingEnergy: 3200m, daysAgo: 14) with { PluggedInAt = results.From },
                TestResults.IdleSession(daysAgo: 3),
                TestResults.Session(missingEnergy: 3200m, daysAgo: 2),
                TestResults.Session()
            ]
        });

        // Act
        var page = host.RenderPage("charging");

        // Assert
        Assert.Equal("1 of 2 times", page.Text("energy-less"));
    }

    [Theory]
    [InlineData(true, "The costs count solar power with what you would have got for selling it, and energy from the house battery with the average price from the grid.")]
    [InlineData(false, "The costs count solar power with what you would have got for selling it.")]
    public async Task WhenCostsAreShown_ThenASentenceSaysWhatSolarPowerCosts(bool hasBattery, string expected)
    {
        // Arrange
        await using var host = new EnergyPageTestHost(
            TestResults.Create(batteryChangeWith: hasBattery ? -4000m : 0m) with { Sessions = [TestResults.Session()] });

        // Act & Assert
        Assert.Equal(expected, host.RenderPage("charging").Text("energy-session-costs"));
    }

    [Fact]
    public async Task WhenThereAreManySessions_ThenTheOlderOnesAreShownOnRequest()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create() with
        {
            Sessions = [.. Enumerable.Range(1, 13).Reverse().Select(daysAgo => TestResults.Session(daysAgo: daysAgo))]
        });
        var page = host.RenderPage("charging");
        var collapsedCount = page.FindAllById("energy-session").Count;

        // Act
        await page.Find("[data-testid=energy-sessions-toggle]").ClickAsync();

        // Assert
        Assert.Equal((10, 13), (collapsedCount, page.FindAllById("energy-session").Count));
    }

    [Fact]
    public async Task WhenNoCarWasPluggedIn_ThenThePageSaysSo()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create());

        // Act & Assert
        Assert.Equal("No car was plugged in yet while everything was recorded.", host.RenderPage("charging").Text("energy-no-sessions"));
    }

    [Theory]
    [InlineData(false, "Simulated: would not have charged –")]
    [InlineData(true, "Simulated: would not have charged yet –")]
    public async Task WhenACarWouldNotHaveCharged_ThenThereIsNoCostThatLooksLikeASaving(bool isOpen, string expected)
    {
        // Arrange
        var session = TestResults.Session(isOpen: isOpen) with
        {
            WithManager = new SessionCharging(null, null, new EnergySplit(), new EnergyCost(), MissingEnergy: 10_000m)
        };
        await using var host = new EnergyPageTestHost(TestResults.Create() with { Sessions = [session] });

        // Act
        var page = host.RenderPage("charging");

        // Assert: how much is missing stands in the same card.
        Assert.Equal(expected, page.Text("energy-session-managed"));
        Assert.Contains("10 kWh", page.Text(isOpen ? "energy-session-open" : "energy-session-missing"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenAPluggedInCarStillWaitsForTheRest_ThenThereIsNoCostEither()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create() with { Sessions = [TestResults.Session(isOpen: true, missingEnergy: 3200m)] });

        // Act & Assert
        Assert.StartsWith("Simulated: 6.8 kWh, 10:15 to 13:15 –", host.RenderPage("charging").Text("energy-session-managed"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenOnlyTheChargesWithLessAreChosen_ThenAllOfThemAreShownAndTheAddressKeepsIt()
    {
        // Arrange: 5 of 10.
        await using var host = new EnergyPageTestHost(TestResults.Create() with
        {
            Sessions = [.. Enumerable.Range(1, 10).Reverse().Select(daysAgo => TestResults.Session(daysAgo: daysAgo, missingEnergy: daysAgo % 2 * 3200m))]
        });
        var page = host.RenderPage("charging");
        var first = (page.Text("energy-sessions-less"), page.Find("[data-testid=energy-sessions-all]").GetAttribute("aria-pressed"));

        // Act
        await page.Find("[data-testid=energy-sessions-less]").ClickAsync();

        // Assert
        Assert.Equal(("Left with less (5)", "true"), first);
        Assert.Equal((5, 5), (page.FindAllById("energy-session").Count, page.FindAllById("energy-session-missing").Count));
        Assert.EndsWith("?tab=charging&charges=less", host.Navigation.Uri, StringComparison.Ordinal);
        Assert.Empty(page.FindAllById("energy-sessions-toggle"));
    }

    [Fact]
    public async Task WhenNoCarLeftWithLess_ThenThereIsNoFilterButALinkToItSaysSo()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create() with { Sessions = [TestResults.Session()] });

        // Act
        var filters = host.RenderPage("charging").FindAllById("energy-sessions-less").Count;
        var page = host.RenderPage("charging&charges=less");

        // Assert
        Assert.Equal((0, "No car would have left with less."), (filters, page.Text("energy-sessions-none")));
    }

    [Fact]
    public async Task WhenTheDayOfAChargeIsKept_ThenALinkLeadsToItAndSelectsWhatTheEnergyManagerWouldHaveDone()
    {
        // Arrange: the day of the first charge is not kept anymore.
        var results = TimelineDay.Create(
            [Charging(8, 9, 11000m)],
            [Idle(8, 10, LoadReasonKind.WaitingForSurplus), Charging(10, 12, 5500m, reason: LoadReasonKind.OnSurplus)],
            [Session(-100, -99, (-100, -99), (-100, -99)), Session(8, 18, (8, 9), (10, 12))]);
        await using var host = new EnergyPageTestHost(results);
        var page = host.RenderPage("charging");
        var links = page.FindAllById("energy-session-day");

        // Act
        host.Navigation.NavigateTo(Assert.Single(links).GetAttribute("href")!);

        // Assert
        Assert.EndsWith("?tab=day&day=2026-05-19&wallbox=Left&since=20260519T080000Z", host.Navigation.Uri, StringComparison.Ordinal);
        Assert.StartsWith("Charger left, 10:00 to 12:00 With the energy manager", page.Text("energy-details"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenACarStaysOverNight_ThenItsDayIsTheOneOfThePlugIn()
    {
        // Arrange: the second one stays for two nights.
        await using var host = new EnergyPageTestHost(TestResults.Create() with
        {
            Sessions = [Session(-6, 42, (-6, -5), (-6, -5)), Session(18, 31.25, (18, 19), (19, 20))]
        });

        // Act
        var sessions = host.RenderPage("charging").FindAllById("energy-session");

        // Assert: a morning is the next one, unless there is another night between.
        Assert.StartsWith("Yesterday, Tue 19 May Charger left, 18:00 to 07:15", sessions[0].Text(), StringComparison.Ordinal);
        Assert.StartsWith("Mon 18 May Charger left, 18:00 to Wed 20 May 18:00", sessions[1].Text(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenACarStillCharges_ThenItsSavingIsNotKnownYet()
    {
        // Arrange: today until 14:00, really still and with the energy manager until 13:00.
        await using var host = new EnergyPageTestHost(TestResults.Create() with { Sessions = [Session(32, null, (36, null), (36, 37))] });

        // Act
        var page = host.RenderPage("charging");

        // Assert
        Assert.StartsWith("Today, Wed 20 May Charger left, plugged in since 08:00", page.Text("energy-session"), StringComparison.Ordinal);
        Assert.StartsWith("Real: 10 kWh since 12:00, still charging", page.Text("energy-session-real"), StringComparison.Ordinal);
        Assert.Equal("Saved –", page.Text("energy-session-saved"));
    }

    [Fact]
    public async Task WhenTheHouseHasNoBattery_ThenTheOnlyLegendHasNone()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create(batteryChangeWith: 0m) with { Sessions = [TestResults.Session(), TestResults.Session()] });

        // Act & Assert: one for a phone and one in the headings, of which the style shows one.
        Assert.Equal(["Sun Grid", "Sun Grid"], host.RenderPage("charging").FindAllById("energy-legend").Select(legend => legend.Text()));
    }

    [Fact]
    public async Task WhenMidnightPassesWithoutNewResults_ThenTheChargeIsFromYesterday()
    {
        // Arrange: it is 14:03.
        await using var host = new EnergyPageTestHost(TestResults.Create() with { Sessions = [TestResults.Session(daysAgo: 0)] });
        var page = host.RenderPage("charging");
        var before = page.Find(".energy-session-date").Text();

        // Act
        host.Time.Advance(TimeSpan.FromHours(10));

        // Assert
        Assert.Equal("Today, Wed 20 May", before);
        await page.WaitForAssertionAsync(() => Assert.Equal("Yesterday, Wed 20 May", page.Find(".energy-session-date").Text()), TestTimeouts.Default);
    }

    [Theory]
    [InlineData(null, null, "before 08:00 to 18:00", "took no power after that", "would have taken no power after that")]
    [InlineData(8d, 9d, "before 08:00 to 18:00", "10 kWh, before 08:00 to 09:00", "10 kWh, 08:00 to 09:00")]
    [InlineData(10d, 11d, "before 08:00 to 18:00", "10 kWh, 10:00 to 11:00", "10 kWh, 10:00 to 11:00")]
    public async Task WhenTheCarWasAlreadyThereAtTheStart_ThenNothingIsSaidAboutTheTimeBefore(
        double? started, double? ended, string period, string real, string managed)
    {
        // Arrange: the recording begins at 08:00 of the day before.
        (double From, double? To)? charging = started is { } from ? (from, ended) : null;
        await using var host = new EnergyPageTestHost(TestResults.Create() with { From = At(8), Sessions = [Session(8, 18, charging, charging)] });

        // Act
        var page = host.RenderPage("charging");

        // Assert
        Assert.StartsWith($"Yesterday, Tue 19 May Charger left, {period}", page.Text("energy-session"), StringComparison.Ordinal);
        Assert.StartsWith($"Real: {real}", page.Text("energy-session-real"), StringComparison.Ordinal);
        Assert.StartsWith($"Simulated: {managed}", page.Text("energy-session-managed"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenTheCarThatWasAlreadyThereIsStillPluggedIn_ThenItWasPluggedInBeforeTheStart()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create() with { From = At(8), Sessions = [Session(8, null, null, null)] });

        // Act & Assert
        Assert.Contains("Charger left, plugged in since before 08:00", host.RenderPage("charging").Text("energy-session"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenTheCostsAreRounded_ThenTheSavingIsTheirDifference()
    {
        // Arrange: 2.222 before they are rounded.
        var session = TestResults.Session();
        await using var host = new EnergyPageTestHost(TestResults.Create() with
        {
            Sessions =
            [
                session with
                {
                    Real = session.Real with { Cost = new EnergyCost(0m, 0m, 3.506m) },
                    WithManager = session.WithManager with { Cost = new EnergyCost(0m, 0m, 1.284m) }
                }
            ]
        });

        // Act
        var page = host.RenderPage("charging");

        // Assert
        Assert.Contains("$3.51", page.Text("energy-session-real"), StringComparison.Ordinal);
        Assert.Contains("$1.28", page.Text("energy-session-managed"), StringComparison.Ordinal);
        Assert.Equal("Saved $2.23", page.Text("energy-session-saved"));
    }

    [Fact]
    public async Task WhenBothCarsChargeSinceTheStart_ThenOnlyTheRealOneCanHaveBegunEarlier()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create() with { From = At(32), Sessions = [Session(32, null, (32, null), (32, null))] });

        // Act
        var page = host.RenderPage("charging");

        // Assert
        Assert.StartsWith("Real: 10 kWh since before 08:00, still charging", page.Text("energy-session-real"), StringComparison.Ordinal);
        Assert.StartsWith("Simulated: 10 kWh since 08:00, still charging", page.Text("energy-session-managed"), StringComparison.Ordinal);
    }

    private static SessionResult WithLevels(SessionResult session, decimal atPlugIn, decimal real, decimal withManager) => session with
    {
        Vehicle = new SessionVehicle("Small car", atPlugIn, 0.3m),
        Real = session.Real with { Level = real },
        WithManager = session.WithManager with { Level = withManager }
    };
}
