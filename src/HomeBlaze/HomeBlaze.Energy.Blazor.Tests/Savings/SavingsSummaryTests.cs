using Bunit;
using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Blazor.Tests.Testing;
using HomeBlaze.Energy.Results.RealManager;

namespace HomeBlaze.Energy.Blazor.Tests.Savings;

public class SavingsSummaryTests
{
    [Fact]
    public async Task WhenTheManagerSaves_ThenTheSavingItsAverageAndItsPartsAreShown()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create(missingEnergyWith: 2000m));

        // Act
        var page = host.RenderPage();

        // Assert
        Assert.Equal("$11.50", page.Text("energy-saving"));
        Assert.Equal("About $0.82 per day on average", page.Text("energy-saving-note"));
        Assert.Equal(("$50.00", "$38.50"), (page.Text("energy-cost-without"), page.Text("energy-cost-with")));
        Assert.Equal(
            ["$37.00", "$1.00", "$0.50", "$38.50", "$50.00", "$11.50"],
            page.FindAll("[data-testid=energy-saving-details] td").Select(cell => cell.Text()));
        Assert.Equal("All days are from the same season, in others the result will be different.", page.Text("energy-saving-changes"));
        Assert.Empty(page.FindAllById("energy-saving-hint"));
    }

    [Fact]
    public async Task WhenTheHouseHasNoBattery_ThenNothingOnThePageMentionsOne()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create(batteryChangeWith: 0m, missingEnergyWith: 2000m) with
        {
            NegativePvEnergy = 0.5m,
            Sessions = [TestResults.Session()],
            DayProfiles = [TestResults.Profile(new DateOnly(2026, 5, 20))]
        });
        host.AddManager("Other", TestResults.Create(batteryChangeWith: 0m));
        host.Decide(LoadReasonKind.OnGridAllowance, 4140m);

        // Act
        var page = host.RenderPage();

        // Assert
        Assert.Equal(
            ["$37.00", "$0.50", "$37.50", "$50.00", "$12.50"],
            page.FindAll("[data-testid=energy-saving-details] td").Select(cell => cell.Text()));

        // A car without energy from a battery names none either, so only the test session does.
        var text = page.Find("[data-testid=energy-page]").Text().Replace("Battery 1 kWh", string.Empty, StringComparison.Ordinal);
        Assert.DoesNotContain("battery", text, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(14, "What do I save?", "In 14 days you have saved", "Has saved", null)]
    [InlineData(3, "What would I save?", "In 14 days you would have saved", "Would have saved", "The energy manager really controlled your cars in 3 days of it, the rest is simulated.")]
    public async Task WhenTheManagerReallyControlledTheCars_ThenTheSavingIsOnlyRealWhenItDidSoAllTheTime(
        int days, string title, string label, string widgetLabel, string? note)
    {
        // Arrange
        var results = TestResults.Create();
        await using var host = new EnergyPageTestHost(results with { ActivePeriods = [new ActivePeriod(results.To.AddDays(-days), results.To)] });

        // Act
        var (page, widget) = (host.RenderPage(), host.RenderWidget());

        // Assert
        Assert.Equal(title, page.FindAll("h2")[0].Text());
        Assert.Contains(label, page.Text("energy-section-savings"), StringComparison.Ordinal);
        Assert.Contains(widgetLabel, widget.Text("energy-widget"), StringComparison.Ordinal);
        Assert.Equal(note is not null, page.Text("energy-saving-changes").StartsWith(note ?? "The energy manager", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(2000, "Energy that the cars did not get (2 kWh)", "$0.50")]
    [InlineData(-2000, "More energy in the cars (2 kWh)", "-$0.50")]
    [InlineData(-40, "More energy in the cars (less than 0.1 kWh)", "-$0.01")]
    [InlineData(0, "Energy that the cars did not get (0 kWh)", "$0.00")]
    public async Task WhenTheCarsGetMoreOrLessEnergy_ThenTheAmountHasItsEnergy(int missingEnergy, string label, string amount)
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create(missingEnergyWith: missingEnergy));

        // Act
        var row = host.RenderPage().FindAll("[data-testid=energy-saving-details] tr")[2];

        // Assert
        Assert.Equal($"{label} {amount}", row.Text());
    }

    [Fact]
    public async Task WhenTheSavingIsSlightlyNegative_ThenItIsAboutZero()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create(costWith: 50.3m, batteryChangeWith: 0m));

        // Act
        var page = host.RenderPage();

        // Assert
        Assert.Equal("About zero", page.Text("energy-saving"));
    }

    [Fact]
    public async Task WhenTheManagerCostsMore_ThenThePageSaysSo()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create(costWith: 55m, batteryChangeWith: 0m));

        // Act
        var page = host.RenderPage();

        // Assert
        Assert.Equal("$5.00", page.Text("energy-saving"));
        Assert.Contains("In 14 days you would have paid more", page.Text("energy-section-savings"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenTheHouseEarnsMoney_ThenThereAreNoBarsButAnExplanation()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create(costWithout: 3m, costWith: -5m, batteryChangeWith: 0m));

        // Act
        var page = host.RenderPage();

        // Assert
        Assert.Equal("-$5.00", page.Text("energy-cost-with"));
        Assert.Empty(page.FindAll(".energy-cost-bar"));
        Assert.Contains("A cost below zero means that you would have earned money.", page.Text("energy-section-savings"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenTheMetersDoNotAddUp_ThenPageAndWidgetSayNotToRelyOnTheSaving()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create() with { NegativeConsumption = 0.5m });

        // Act
        var page = host.RenderPage();
        var widget = host.RenderWidget();

        // Assert
        Assert.Equal(
            "Do not rely on these numbers yet: the simulation does not fit your meters. What to do is in the tab Check .", page.Text("energy-saving-doubtful"));
        Assert.EndsWith("/pages/Energy?tab=check", page.Find("[data-testid=energy-saving-check]").GetAttribute("href"), StringComparison.Ordinal);
        Assert.Contains("energy-figure-doubtful", page.Find("[data-testid=energy-saving]").ClassName, StringComparison.Ordinal);
        Assert.True(page.Markup.IndexOf("energy-saving-doubtful", StringComparison.Ordinal) < page.Markup.IndexOf("energy-figure-doubtful", StringComparison.Ordinal));
        Assert.Equal("Not reliable yet, see the page", widget.Text("energy-widget-doubtful"));
    }

    [Fact]
    public async Task WhenACarIsPluggedIn_ThenOneLineSaysThatTheSavingCanChange()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create() with { Sessions = [TestResults.Session(isOpen: true)] });

        // Act
        var page = host.RenderPage();

        // Assert
        Assert.StartsWith("This can still change, because a car is plugged in.", page.Text("energy-saving-changes"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenThereAreFewDays_ThenAHintSaysThatTheySayLittle()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create(days: 3));

        // Act
        var page = host.RenderPage();

        // Assert
        Assert.Equal("This says little yet, after 3 days. Come back after some weeks.", page.Text("energy-saving-hint"));
    }

    [Fact]
    public async Task WhenAllDaysAreFromOneSeason_ThenTheSameLineSaysSoWithoutABox()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(
            TestResults.Create(to: new DateTimeOffset(2026, 12, 19, 14, 0, 0, TimeSpan.Zero)) with { Sessions = [TestResults.Session(isOpen: true)] });

        // Act
        var page = host.RenderPage();

        // Assert
        Assert.Equal(
            "This can still change, because a car is plugged in. All days are from the same season, in others the result will be different.",
            page.Find("[data-testid=energy-saving-changes]").Text());
        Assert.Empty(page.FindAllById("energy-saving-hint"));
    }

    [Fact]
    public async Task WhenCarsWouldLeaveWithLess_ThenOverviewAndWidgetSaySoNextToTheSavingAndLeadToThem()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create() with
        {
            Sessions = [TestResults.Session(daysAgo: 3, missingEnergy: 3200m), TestResults.Session(daysAgo: 2), TestResults.Session(daysAgo: 1)]
        });

        // Act
        var page = host.RenderPage();
        var widget = host.RenderWidget();
        var overview = (page.Text("energy-less"), page.Find("[data-testid=energy-less-link]").GetAttribute("href"));
        var link = widget.Find("[data-testid=energy-widget-less] a").GetAttribute("href");

        // Assert
        Assert.Equal(("1 of 3 times", "http://localhost/pages/Energy?tab=charging&charges=less"), overview);
        Assert.Equal(("1 time a car would have left with less", "/pages/Energy?tab=charging&charges=less"), (widget.Text("energy-widget-less"), link));
    }

    [Fact]
    public async Task WhenNoCarWouldLeaveWithLess_ThenOverviewSaysSoAndTheWidgetNothing()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create() with { Sessions = [TestResults.Session()] });

        // Act
        var (page, widget) = (host.RenderPage(), host.RenderWidget());

        // Assert
        Assert.Equal(("Never", "in 1 charge"), (page.Text("energy-less"), page.Text("energy-less-note")));
        Assert.Empty(widget.FindAllById("energy-widget-less"));
    }

    [Fact]
    public async Task WhenTheCostsAreShown_ThenTheirHeadingSaysWhatTheyAreFor()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create());

        // Act & Assert
        Assert.Equal("Electricity for the whole house, 14 days", host.RenderPage().Find("[data-testid=energy-section-savings] h3").Text());
    }

    [Fact]
    public async Task WhenTheBatteryEndsWithTheSameEnergy_ThenThereIsNoLineAboutNothing()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create(batteryChangeWith: -4m));

        // Act & Assert
        Assert.Equal(
            ["$37.00", "$0.00", "$37.00", "$50.00", "$13.00"],
            host.RenderPage().FindAll("[data-testid=energy-saving-details] td").Select(cell => cell.Text()));
    }

    [Fact]
    public async Task WhenOnlySomeMinutesAreRecorded_ThenAllSentencesFitToThem()
    {
        // Arrange: 14 minutes of a day.
        await using var host = new EnergyPageTestHost(TestResults.Create(days: 1, coveredShare: 0.01m));

        // Act
        var (page, widget) = (host.RenderPage(), host.RenderWidget());

        // Assert
        Assert.Contains("In less than 1 hour you would have saved", page.Text("energy-section-savings"), StringComparison.Ordinal);
        Assert.Equal("Electricity for the whole house, less than 1 hour", page.Find("[data-testid=energy-section-savings] h3").Text());
        Assert.Equal("This says little yet, after less than 1 hour. Come back after some weeks.", page.Text("energy-saving-hint"));
        Assert.Contains("in less than 1 hour", widget.Text("energy-widget"), StringComparison.Ordinal);
    }
}
