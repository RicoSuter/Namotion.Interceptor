using HomeBlaze.Energy.Blazor.Savings;
using HomeBlaze.Energy.Blazor.Tests.Testing;

namespace HomeBlaze.Energy.Blazor.Tests.Savings;

public class SavingSummaryTests
{
    [Fact]
    public void WhenTheManagerSaves_ThenTheCostWithItContainsTheBatteryAndTheMissingEnergy()
    {
        // Arrange: 13 less to pay, 4 kWh less in the battery and 2 kWh less in the car at 0.25 each.
        var results = TestResults.Create(missingEnergyWith: 2000m);

        // Act
        var summary = SavingSummary.Create(results, "USD");

        // Assert
        Assert.Equal(SavingKind.Saves, summary.Kind);
        Assert.Equal((50m, 38.5m, 11.5m), (summary.CostWithoutManager, summary.CostWithManager, summary.Saving));
        Assert.Equal(14m, summary.CoveredDays);
        Assert.Equal(11.5m / 14m, summary.SavingPerDay);
    }

    [Theory]
    [InlineData(49.5, nameof(SavingKind.AboutZero))]
    [InlineData(50.5, nameof(SavingKind.AboutZero))]
    [InlineData(49.4, nameof(SavingKind.Saves))]
    [InlineData(50.6, nameof(SavingKind.CostsMore))]
    public void WhenTheSavingIsWithinOnePercentOfTheCost_ThenItIsAboutZero(double costWith, string expected)
    {
        // Act
        var summary = SavingSummary.Create(TestResults.Create(costWith: (decimal)costWith, batteryChangeWith: 0m), "USD");

        // Assert
        Assert.Equal(expected, summary.Kind.ToString());
    }

    [Fact]
    public void WhenTheHouseEarnsMoneyWithoutTheManager_ThenAFewCentsAreStillAboutZero()
    {
        // Act
        var summary = SavingSummary.Create(TestResults.Create(costWithout: -50m, costWith: -50.4m, batteryChangeWith: 0m), "USD");

        // Assert
        Assert.Equal(SavingKind.AboutZero, summary.Kind);
    }

    [Fact]
    public void WhenLessThanADayIsCovered_ThenThereIsNoSavingPerDay()
    {
        // Act
        var summary = SavingSummary.Create(TestResults.Create(days: 1, coveredShare: 0.9m), "USD");

        // Assert
        Assert.Null(summary.SavingPerDay);
    }

    [Theory]
    [InlineData(6, 5, true, true)]
    [InlineData(7, 7, false, true)]
    [InlineData(14, 1, false, true)]
    [InlineData(30, 12, false, false)]
    [InlineData(40, 3, false, false)]
    public void WhenTheDaysAreFewOrFromOneSeason_ThenTheSummarySaysSo(int days, int month, bool hasFewDays, bool hasOneSeason)
    {
        // Act
        var summary = SavingSummary.Create(TestResults.Create(days: days, to: new DateTimeOffset(2026, month, 20, 0, 0, 0, TimeSpan.Zero)), "USD");

        // Assert
        Assert.Equal((hasFewDays, hasOneSeason), (summary.HasFewDays, summary.HasOneSeason));
    }

    [Theory]
    [InlineData("USD", 50.01, 38.00, 12.01)]
    [InlineData("JPY", 50, 38, 12)]
    [InlineData(null, 50.01, 38.00, 12.01)]
    public void WhenTheAmountsAreRounded_ThenTheSavingIsTheDifferenceOfWhatIsShown(string? currency, double without, double with, double saving)
    {
        // Arrange: 12.002 before they are rounded.
        var results = TestResults.Create(costWithout: 50.006m, costWith: 37.004m);

        // Act
        var summary = SavingSummary.Create(results, currency);

        // Assert
        Assert.Equal(((decimal)without, (decimal)with, (decimal)saving), (summary.CostWithoutManager, summary.CostWithManager, summary.Saving));
        Assert.Equal(summary.CostWithManager, summary.BoughtWithManager + summary.BatteryCost + summary.MissingEnergyCost);
    }

    [Theory]
    [InlineData(0.504, 0.506, nameof(SavingKind.CostsMore), -0.01)]
    [InlineData(0.506, 0.504, nameof(SavingKind.Saves), 0.01)]
    [InlineData(0.504, 0.496, nameof(SavingKind.AboutZero), 0)]
    public void WhenTheAmountsAreTiny_ThenTheKindFitsWhatIsShown(double without, double with, string expected, double saving)
    {
        // Arrange
        var results = TestResults.Create(costWithout: (decimal)without, costWith: (decimal)with, batteryChangeWith: 0m);

        // Act
        var summary = SavingSummary.Create(results, "USD");

        // Assert
        Assert.Equal((expected, (decimal)saving), (summary.Kind.ToString(), summary.Saving));
    }
}
