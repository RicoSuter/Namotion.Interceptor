using HomeBlaze.Energy.Blazor.Reliability;
using HomeBlaze.Energy.Blazor.Tests.Testing;

namespace HomeBlaze.Energy.Blazor.Tests.Reliability;

public class ReliabilityCheckTests
{
    [Fact]
    public void WhenTheSimulationIsCloseToTheMeters_ThenItIsReliable()
    {
        // Act: every day, the simulation buys 0.4 kWh more and sells 0.1 kWh less of 20 kWh.
        var check = ReliabilityCheck.Create(TestResults.Create(), hasBattery: true);

        // Assert
        Assert.Equal(ReliabilityLevel.Good, check.Level);
        Assert.Equal(0.025m, check.Deviation);
        Assert.Empty(check.Hints);
    }

    [Theory]
    [InlineData(12_000, nameof(ReliabilityLevel.Good))]
    [InlineData(12_080, nameof(ReliabilityLevel.Good))]
    [InlineData(12_200, nameof(ReliabilityLevel.Fair))]
    [InlineData(14_000, nameof(ReliabilityLevel.Fair))]
    [InlineData(14_200, nameof(ReliabilityLevel.Poor))]
    public void WhenTheSimulationIsFurtherAway_ThenTheLevelIsLower(int importedEnergy, string expected)
    {
        // Arrange: 20 kWh were really bought and sold. The level fits the shown whole percent, so 10.4% count as 10%.
        var results = TestResults.Create();
        results = results with { Days = [results.Days[0] with { WithoutManager = TestResults.Totals(3m, importedEnergy, 10_000m) }] };

        // Act & Assert
        Assert.Equal(expected, ReliabilityCheck.Create(results, hasBattery: true).Level.ToString());
    }

    [Fact]
    public void WhenTheManagerWasActive_ThenItsHouseIsComparedWithTheMeters()
    {
        // Arrange: without the manager, the house would have bought much more.
        var results = TestResults.Create();
        results = results with
        {
            Days =
            [
                results.Days[0] with
                {
                    ActiveShare = 1m,
                    WithoutManager = TestResults.Totals(6m, 20_000m, 14_000m),
                    Reference = TestResults.Totals(3.1m, 10_400m, 9_900m)
                }
            ]
        };

        // Act
        var check = ReliabilityCheck.Create(results, hasBattery: true);

        // Assert
        Assert.Equal((ReliabilityLevel.Good, 0.025m), (check.Level, check.Deviation));
    }

    [Fact]
    public void WhenACarIsStillPluggedIn_ThenOnlyTheDaysBeforeAreCompared()
    {
        // Arrange: the car that arrived today has charged in the simulation, but not really.
        var results = TestResults.Create();
        var today = results.Days[^1] with { IsPreliminary = true, WithoutManager = TestResults.Totals(9m, 40_000m) };
        results = results with { Days = [results.Days[0], today] };

        // Act
        var check = ReliabilityCheck.Create(results, hasBattery: true);

        // Assert
        Assert.Equal((0.025m, true), (check.Deviation, check.LeavesOutDays));
        Assert.Equal(new GridTotals(10_000m, 10_000m, 3m), check.Real);
    }

    [Fact]
    public void WhenACarIsPluggedInSinceTheFirstDay_ThenTheDeviationIsUnknown()
    {
        // Arrange
        var results = TestResults.Create();
        results = results with { Days = [results.Days[0] with { IsPreliminary = true }] };

        // Act
        var check = ReliabilityCheck.Create(results, hasBattery: true);

        // Assert
        Assert.Equal((ReliabilityLevel.Unknown, null), (check.Level, check.Deviation));
    }

    [Fact]
    public void WhenTheRecordingStartedLater_ThenTheCoveredShareCountsFromThen()
    {
        // Arrange: 7 of 14 days, without a gap since the recording began.
        var results = TestResults.Create(coveredShare: 0.5m) with { CoveredFrom = TestResults.Now.AddDays(-7) };

        // Act & Assert
        Assert.Equal(1m, ReliabilityCheck.Create(results, hasBattery: true).CoveredShare);
    }

    [Theory]
    [InlineData(0.10, 0.20, 14, 0)]
    [InlineData(0.11, 0, 14, 1)]
    [InlineData(0, 0.21, 14, 1)]
    [InlineData(0, 0.21, 6, 0)]
    [InlineData(0.11, 0.21, 14, 2)]
    public void WhenMuchEnergyIsNegative_ThenThereIsAHint(double negativeConsumption, double negativePvEnergy, int days, int expectedCount)
    {
        // Act
        var check = ReliabilityCheck.Create(TestResults.Create(days: days) with
        {
            NegativeConsumption = (decimal)negativeConsumption,
            NegativePvEnergy = (decimal)negativePvEnergy
        }, hasBattery: true);

        // Assert
        Assert.Equal(expectedCount, check.Hints.Length);
    }
}
