using HomeBlaze.Energy.Surplus;

namespace HomeBlaze.Energy.Tests.Surplus;

public class SurplusCalculatorTests
{
    [Fact]
    public void WhenExportingWithoutBattery_ThenSurplusIsTheExportWithoutResidual()
    {
        // Arrange
        var reading = new SiteReading(-5000m, null, null);

        // Act
        var result = SurplusCalculator.Calculate(reading, new SiteOptions(), 0m);

        // Assert
        Assert.Equal(4900m, result.Surplus);
        Assert.Equal(BatteryRule.NoBattery, result.BatteryRule);
    }

    [Fact]
    public void WhenBatteryDischarges_ThenItCountsAgainstTheSurplus()
    {
        // Arrange
        var reading = new SiteReading(0m, 1000m, 0.8m);

        // Act
        var result = SurplusCalculator.Calculate(reading, new SiteOptions(), 4140m);

        // Assert
        Assert.Equal(3040m, result.Surplus);
    }

    [Fact]
    public void WhenBatteryIsAbovePriority_ThenItsChargingPowerIsAvailable()
    {
        // Arrange
        var reading = new SiteReading(-1000m, -3000m, 0.5m);

        // Act
        var result = SurplusCalculator.Calculate(reading, new SiteOptions(), 0m);

        // Assert
        Assert.Equal(3900m, result.Surplus);
        Assert.Equal(BatteryRule.SharesWithLoads, result.BatteryRule);
    }

    [Theory]
    [InlineData(0.4, 3900, "SharesWithLoads")]
    [InlineData(0.39, 900, "ChargesFirst")]
    public void WhenBatteryIsExactlyAtPriority_ThenItAlreadySharesWithLoads(double level, int expectedSurplus, string expectedRuleName)
    {
        // Arrange
        var expectedRule = Enum.Parse<BatteryRule>(expectedRuleName);
        var reading = new SiteReading(-1000m, -3000m, (decimal)level);

        // Act
        var result = SurplusCalculator.Calculate(reading, new SiteOptions { PriorityLevel = 0.4m }, 0m);

        // Assert
        Assert.Equal(expectedSurplus, result.Surplus);
        Assert.Equal(expectedRule, result.BatteryRule);
    }

    [Fact]
    public void WhenBatteryIsBelowPriority_ThenItsChargingPowerIsReserved()
    {
        // Arrange
        var reading = new SiteReading(-1000m, -3000m, 0.3m);

        // Act
        var result = SurplusCalculator.Calculate(reading, new SiteOptions(), 0m);

        // Assert
        Assert.Equal(900m, result.Surplus);
        Assert.Equal(BatteryRule.ChargesFirst, result.BatteryRule);
    }

    [Fact]
    public void WhenBatteryIsBelowPriorityWithAMaximum_ThenTheMissingShareIsReserved()
    {
        // Arrange
        var reading = new SiteReading(-1000m, -3000m, 0.3m);
        var options = new SiteOptions { MaximumBatteryChargePower = 5000m };

        // Act
        var result = SurplusCalculator.Calculate(reading, options, 0m);

        // Assert
        Assert.Equal(-1100m, result.Surplus);
    }

    [Fact]
    public void WhenBatteryIsBelowPriorityAndDischarging_ThenTheDischargeIsAdded()
    {
        // Arrange
        var reading = new SiteReading(-1000m, 500m, 0.3m);

        // Act
        var result = SurplusCalculator.Calculate(reading, new SiteOptions(), 0m);

        // Assert
        Assert.Equal(400m, result.Surplus);
    }

    [Fact]
    public void WhenBufferIsOffAndBatteryIsFull_ThenTheBufferRulesDoNotApply()
    {
        // Arrange
        var reading = new SiteReading(-1000m, 0m, 1.0m);

        // Act
        var result = SurplusCalculator.Calculate(reading, new SiteOptions(), 0m);

        // Assert
        Assert.Equal(BatteryRule.SharesWithLoads, result.BatteryRule);
    }

    [Theory]
    [InlineData(0.79, "SharesWithLoads")]
    [InlineData(0.8, "KeepsLoadsRunning")]
    [InlineData(0.95, "StartsLoads")]
    public void WhenLevelReachesTheBuffers_ThenTheHigherRuleApplies(double level, string expectedName)
    {
        // Arrange
        var expected = Enum.Parse<BatteryRule>(expectedName);
        var reading = new SiteReading(-1000m, 0m, (decimal)level);
        var options = new SiteOptions { BufferLevel = 0.8m, BufferStartLevel = 0.95m };

        // Act
        var result = SurplusCalculator.Calculate(reading, options, 0m);

        // Assert
        Assert.Equal(expected, result.BatteryRule);
    }

    [Theory]
    [InlineData(1000, null)]
    [InlineData(null, 0.5)]
    public void WhenOnlyOneOfBatteryPowerAndLevelIsSet_ThenThrows(int? power, double? level)
    {
        // Arrange
        var reading = new SiteReading(0m, power, (decimal?)level);

        // Act & Assert
        Assert.Throws<ArgumentException>(() => SurplusCalculator.Calculate(reading, new SiteOptions(), 0m));
    }
}
