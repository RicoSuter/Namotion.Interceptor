using HomeBlaze.Energy.Surplus;

namespace HomeBlaze.Energy.Tests.Surplus;

public class SiteOptionsTests
{
    [Theory]
    [InlineData(-0.01)]
    [InlineData(1.01)]
    [InlineData(40)]
    public void WhenALevelIsNotFromZeroToOne_ThenThrows(double value)
    {
        // Arrange
        var level = (decimal)value;

        // Act & Assert
        Assert.Throws<ArgumentOutOfRangeException>(nameof(SiteOptions.PriorityLevel), () => new SiteOptions { PriorityLevel = level });
        Assert.Throws<ArgumentOutOfRangeException>(nameof(SiteOptions.BufferLevel), () => new SiteOptions { BufferLevel = level });
        Assert.Throws<ArgumentOutOfRangeException>(nameof(SiteOptions.BufferStartLevel), () => new SiteOptions { BufferStartLevel = level });
    }

    [Fact]
    public void WhenAPowerIsNegative_ThenThrows()
    {
        // Act & Assert
        Assert.Throws<ArgumentOutOfRangeException>(nameof(SiteOptions.ResidualPower), () => new SiteOptions { ResidualPower = -1m });
        Assert.Throws<ArgumentOutOfRangeException>(
            nameof(SiteOptions.MaximumBatteryChargePower), () => new SiteOptions { MaximumBatteryChargePower = -1m });
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void WhenTheValuesAreAtTheEndsOfTheirRange_ThenTheyAreAccepted(int value)
    {
        // Act
        var options = new SiteOptions
        {
            PriorityLevel = value, BufferLevel = value, BufferStartLevel = value, ResidualPower = value, MaximumBatteryChargePower = value
        };

        // Assert
        Assert.Equal(value, options.PriorityLevel);
        Assert.Equal(value, options.BufferLevel);
        Assert.Equal(value, options.BufferStartLevel);
        Assert.Equal(value, options.ResidualPower);
        Assert.Equal(value, options.MaximumBatteryChargePower);
        Assert.Null(new SiteOptions { MaximumBatteryChargePower = null }.MaximumBatteryChargePower);
    }
}
