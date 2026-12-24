using HomeBlaze.Energy.Simulation.House;

namespace HomeBlaze.Energy.Tests.Simulation.House;

public class VehicleModelTests
{
    private static readonly TimeSpan Hour = TimeSpan.FromHours(1);

    [Fact]
    public void WhenMoreThanItsMaximumIsOffered_ThenItDrawsItsMaximum()
    {
        // Arrange
        var vehicle = new VehicleModel(50000m, 11000m);

        // Act
        var result = vehicle.Step(20000m, Hour, out var power);

        // Assert
        Assert.Equal(11000m, power);
        Assert.Equal(39000m, result.RemainingEnergy);
    }

    [Fact]
    public void WhenLessThanItsMaximumIsOffered_ThenItDrawsTheOfferedPower()
    {
        // Act
        var result = new VehicleModel(50000m, 11000m).Step(4000m, Hour, out var power);

        // Assert
        Assert.Equal(4000m, power);
        Assert.Equal(46000m, result.RemainingEnergy);
    }

    [Fact]
    public void WhenNothingIsOffered_ThenItDrawsNothing()
    {
        // Arrange
        var vehicle = new VehicleModel(50000m, 11000m);

        // Act
        var result = vehicle.Step(0m, Hour, out var power);

        // Assert
        Assert.Equal(0m, power);
        Assert.Equal(vehicle, result);
    }

    [Fact]
    public void WhenLessThanItsPowerRemains_ThenTheLastStepDrawsOnlyTheRemainingEnergy()
    {
        // Arrange
        var vehicle = new VehicleModel(500m, 11000m);

        // Act
        var result = vehicle.Step(11000m, TimeSpan.FromMinutes(30), out var power);

        // Assert
        Assert.Equal(1000m, power);
        Assert.Equal(0m, result.RemainingEnergy);
    }

    [Fact]
    public void WhenTheEnergyPerStepIsNoFiniteDecimal_ThenTheCarIsFullAfterTheExpectedSteps()
    {
        // Arrange: 100 W for 30 s are 0.8333... Wh.
        var vehicle = new VehicleModel(100m, 100m);

        // Act
        for (var index = 0; index < 120; index++)
        {
            vehicle = vehicle.Step(100m, TimeSpan.FromSeconds(30), out _);
        }

        // Assert
        Assert.Equal(0m, vehicle.RemainingEnergy);
    }

    [Fact]
    public void WhenNothingRemains_ThenItDrawsNothing()
    {
        // Act
        var result = new VehicleModel(0m, 11000m).Step(11000m, Hour, out var power);

        // Assert
        Assert.Equal(0m, power);
        Assert.Equal(0m, result.RemainingEnergy);
    }

    [Fact]
    public void WhenItsMaximumIsZero_ThenItDrawsNothing()
    {
        // Act
        var result = new VehicleModel(500m, 0m).Step(11000m, Hour, out var power);

        // Assert
        Assert.Equal((0m, 500m), (power, result.RemainingEnergy));
    }

    [Fact]
    public void WhenArgumentsAreInvalid_ThenThrows()
    {
        // Arrange
        var vehicle = new VehicleModel(500m, 11000m);

        // Act & Assert
        Assert.Throws<ArgumentOutOfRangeException>(() => new VehicleModel(-1m, 11000m));
        Assert.Throws<ArgumentOutOfRangeException>(() => new VehicleModel(500m, -1m));
        Assert.Throws<ArgumentOutOfRangeException>(() => vehicle.Step(-1m, Hour, out _));
        Assert.Throws<ArgumentOutOfRangeException>(() => vehicle.Step(11000m, TimeSpan.Zero, out _));
    }
}
