using HomeBlaze.Energy.Loads.Setpoints;


namespace HomeBlaze.Energy.Tests.Loads.Setpoints;

public class LoadPowerModelTests
{
    [Theory]
    [InlineData(7000, 6900)]
    [InlineData(99999, 11040)]
    [InlineData(100, 4140)]
    [InlineData(4140, 4140)]
    [InlineData(10999, 10350)]
    public void WhenContinuousModelRoundsDown_ThenReturnsLargestSupportedPowerNotAbove(decimal power, decimal expected)
    {
        // Arrange
        var model = new ContinuousPowerModel(4140, 11040, 690, 3);

        // Act
        var result = model.RoundDown(power);

        // Assert
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData(5000, 5520)]
    [InlineData(200, 4140)]
    [InlineData(99999, 11040)]
    [InlineData(5520, 5520)]
    [InlineData(10400, 11040)]
    public void WhenContinuousModelRoundsUp_ThenReturnsSmallestSupportedPowerNotBelow(decimal power, decimal expected)
    {
        // Arrange
        var model = new ContinuousPowerModel(4140, 11040, 690, 3);

        // Act
        var result = model.RoundUp(power);

        // Assert
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData(3220, 6220, 3000, 13)]
    [InlineData(460, 1960, 1500, 13)]
    [InlineData(3220, 6720, 3500, 13)]
    [InlineData(1000, 2000, 1000, 3)]
    [InlineData(1380, 3680, 230, 7)]
    public void WhenAContinuousModelRoundsAPowerItReturned_ThenThePowerStays(int minimum, int maximum, int range, int steps)
    {
        // Arrange
        var model = new ContinuousPowerModel(minimum, maximum, (decimal)range / steps, 3);

        for (decimal power = minimum; power <= maximum; power += 7m)
        {
            // Act
            var down = model.RoundDown(power);
            var up = model.RoundUp(power);

            // Assert
            Assert.InRange(down, minimum, power);
            Assert.InRange(up, power, maximum);
            Assert.Equal([down, down, up, up], [model.RoundDown(down), model.RoundUp(down), model.RoundDown(up), model.RoundUp(up)]);
        }
    }

    [Fact]
    public void WhenMaximumLiesBetweenTwoSteps_ThenMaximumIsSupportedToo()
    {
        // Arrange
        var model = new ContinuousPowerModel(1000, 2500, 1000, 1);

        // Act & Assert
        Assert.Equal(2000, model.RoundDown(2400));
        Assert.Equal(2500, model.RoundDown(2500));
        Assert.Equal(2500, model.RoundUp(2100));
    }

    [Fact]
    public void WhenSetpointsAreCreated_ThenKindAndPowerAreSet()
    {
        // Act & Assert
        Assert.Equal(LoadSetpointKind.Off, LoadSetpoint.Off.Kind);
        Assert.Equal(LoadSetpointKind.Normal, LoadSetpoint.Normal.Kind);
        Assert.Equal(new LoadSetpoint(LoadSetpointKind.Power, 1500), LoadSetpoint.OfPower(1500));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void WhenSetpointPowerIsNotPositive_ThenThrows(decimal power)
    {
        // Act & Assert
        Assert.Throws<ArgumentOutOfRangeException>(() => LoadSetpoint.OfPower(power));
    }

    [Theory]
    [InlineData(0, 100, 10, 1)]
    [InlineData(-1, 100, 10, 1)]
    [InlineData(100, 99, 10, 1)]
    [InlineData(100, 200, 0, 1)]
    [InlineData(100, 200, -1, 1)]
    [InlineData(100, 200, 10, 2)]
    [InlineData(100, 200, 10, 0)]
    public void WhenArgumentsAreInvalid_ThenConstructorThrows(int minimumPower, int maximumPower, int resolution, int phases)
    {
        // Act & Assert
        Assert.Throws<ArgumentOutOfRangeException>(() => new ContinuousPowerModel(minimumPower, maximumPower, resolution, phases));
    }
}
