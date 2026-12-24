using HomeBlaze.Energy.Simulation.House;

namespace HomeBlaze.Energy.Tests.Simulation.House;

public class LoadEnergyTests
{
    private static readonly TimeSpan Hour = TimeSpan.FromHours(1);

    [Fact]
    public void WhenThePvCoversEverything_ThenTheLoadComesFromPv()
    {
        // Arrange
        var step = new HouseStep(-1000m, 0m, 0m, 6000m, 5000m);

        // Act
        var split = LoadEnergy.Create(step, 1000m).Share(4000m, Hour);

        // Assert
        Assert.Equal(new EnergySplit(4000m, 0m, 0m), split);
    }

    [Fact]
    public void WhenTheBaseLoadTakesPvFirst_ThenOnlyTheRestOfPvGoesToTheLoad()
    {
        // Arrange
        var step = new HouseStep(0m, 0m, 0m, 3000m, 3000m);

        // Act
        var split = LoadEnergy.Create(step, 1000m).Share(2000m, Hour);

        // Assert
        Assert.Equal(new EnergySplit(2000m, 0m, 0m), split);
    }

    [Fact]
    public void WhenPvAndBatteryAreUsed_ThenTheLoadGetsPvFirstThenBattery()
    {
        // Arrange
        var step = new HouseStep(0m, 2500m, 0.5m, 2000m, 4500m);

        // Act
        var split = LoadEnergy.Create(step, 1500m).Share(3000m, Hour);

        // Assert
        Assert.Equal(new EnergySplit(500m, 2500m, 0m), split);
    }

    [Fact]
    public void WhenAllThreeSourcesAreUsed_ThenThePartsAddUpToTheEnergy()
    {
        // Arrange
        var step = new HouseStep(1500m, 1000m, 0.5m, 1500m, 4000m);

        // Act
        var split = LoadEnergy.Create(step, 500m).Share(3500m, Hour);

        // Assert
        Assert.Equal(new EnergySplit(1000m, 1000m, 1500m), split);
    }

    [Fact]
    public void WhenTheBaseLoadNeedsMoreThanThePv_ThenItTakesTheBatteryBeforeTheLoads()
    {
        // Arrange
        var step = new HouseStep(1000m, 2000m, 0.5m, 0m, 3000m);

        // Act
        var split = LoadEnergy.Create(step, 1000m).Share(2000m, Hour);

        // Assert
        Assert.Equal(new EnergySplit(0m, 1000m, 1000m), split);
    }

    [Fact]
    public void WhenTheBatteryCharges_ThenItDoesNotSupplyTheLoad()
    {
        // Arrange
        var step = new HouseStep(0m, -1000m, 0.5m, 4000m, 3000m);

        // Act
        var split = LoadEnergy.Create(step, 1000m).Share(2000m, Hour);

        // Assert
        Assert.Equal(new EnergySplit(2000m, 0m, 0m), split);
    }

    [Fact]
    public void WhenTwoLoadsShare_ThenEachSourceIsDividedInProportionToPower()
    {
        // Arrange
        var step = new HouseStep(1000m, 1000m, 0.5m, 2000m, 4000m);
        var energy = LoadEnergy.Create(step, 0m);

        // Act
        var first = energy.Share(1000m, Hour);
        var second = energy.Share(3000m, Hour);

        // Assert
        Assert.Equal(new EnergySplit(500m, 250m, 250m), first);
        Assert.Equal(new EnergySplit(1500m, 750m, 750m), second);
    }

    [Fact]
    public void WhenThereIsNoLoadPower_ThenTheSplitIsZero()
    {
        // Arrange
        var step = new HouseStep(500m, 0m, 0m, 0m, 500m);

        // Act
        var split = LoadEnergy.Create(step, 500m).Share(0m, Hour);

        // Assert
        Assert.Equal(new EnergySplit(0m, 0m, 0m), split);
    }

    [Fact]
    public void WhenTheBaseLoadExceedsTheConsumption_ThenThrows()
    {
        // Act & Assert
        Assert.Throws<ArgumentOutOfRangeException>(() => LoadEnergy.Create(new HouseStep(500m, 0m, 0m, 0m, 500m), 600m));
    }

    [Fact]
    public void WhenTheDurationIsNotAboveZero_ThenThrows()
    {
        // Arrange
        var energy = LoadEnergy.Create(new HouseStep(500m, 0m, 0m, 0m, 500m), 0m);

        // Act & Assert
        Assert.Throws<ArgumentOutOfRangeException>(() => energy.Share(500m, TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => energy.Share(500m, -Hour));
    }

    [Fact]
    public void WhenRandomStepsAreSplit_ThenThePartsAddUpToTheEnergyOfEveryLoadExactly()
    {
        // Arrange
        var house = new VirtualHouse(new BatteryOptions(10000m, 0.1m, 5000m, 5000m, 0.81m), 0.5m);
        var random = new Random(1);
        var duration = TimeSpan.FromSeconds(30);

        // Act & Assert
        for (var index = 0; index < 10000; index++)
        {
            var basePower = random.Next(0, 3000) * 0.37m;
            var first = random.Next(0, 6000) * 0.53m;
            var second = random.Next(0, 6000) * 0.71m;
            house = house.Step(random.Next(0, 12000) * 0.43m, basePower + first + second, duration, out var step);

            var energy = LoadEnergy.Create(step, basePower);
            var firstSplit = energy.Share(first, duration);
            var secondSplit = energy.Share(second, duration);

            Assert.Equal(first * duration.Ticks / TimeSpan.TicksPerHour, firstSplit.FromPv + firstSplit.FromBattery + firstSplit.FromGrid);
            Assert.Equal(second * duration.Ticks / TimeSpan.TicksPerHour, secondSplit.FromPv + secondSplit.FromBattery + secondSplit.FromGrid);
            Assert.True(firstSplit.FromPv >= 0m && firstSplit.FromBattery >= 0m && firstSplit.FromGrid >= 0m);
            Assert.True(secondSplit.FromPv >= 0m && secondSplit.FromBattery >= 0m && secondSplit.FromGrid >= 0m);
        }
    }
}
