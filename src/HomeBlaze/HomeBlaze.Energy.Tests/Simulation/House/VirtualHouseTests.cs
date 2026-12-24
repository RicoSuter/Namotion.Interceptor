using HomeBlaze.Energy.Simulation.House;

namespace HomeBlaze.Energy.Tests.Simulation.House;

public class VirtualHouseTests
{
    private static readonly TimeSpan Step = TimeSpan.FromSeconds(30);

    private static BatteryOptions CreateOptions() => new(10000m, 0.1m, 5000m, 5000m, 0.81m);

    [Fact]
    public void WhenThereIsASurplusAndABattery_ThenTheBatteryChargesAndNothingIsImported()
    {
        // Arrange
        var house = new VirtualHouse(CreateOptions(), 0.5m);

        // Act
        house = house.Step(3000m, 1000m, Step, out var result);

        // Assert
        Assert.Equal(-2000m, result.BatteryPower);
        Assert.Equal(0m, result.GridPower);
        Assert.True(result.BatteryLevel > 0.5m);
        Assert.Equal(result.BatteryLevel, house.BatteryLevel);
    }

    [Fact]
    public void WhenTheBatteryIsFull_ThenTheSurplusIsExported()
    {
        // Arrange
        var house = new VirtualHouse(CreateOptions(), 1m);

        // Act
        house.Step(3000m, 1000m, Step, out var result);

        // Assert
        Assert.Equal(-2000m, result.GridPower);
        Assert.Equal(0m, result.BatteryPower);
    }

    [Fact]
    public void WhenTheBatteryIsAtTheReserve_ThenTheDeficitIsImported()
    {
        // Arrange
        var house = new VirtualHouse(CreateOptions(), 0.1m);

        // Act
        house.Step(0m, 1000m, Step, out var result);

        // Assert
        Assert.Equal(1000m, result.GridPower);
        Assert.Equal(0m, result.BatteryPower);
    }

    [Fact]
    public void WhenTheDeficitExceedsTheDischargePower_ThenTheRestIsImported()
    {
        // Arrange
        var house = new VirtualHouse(CreateOptions(), 0.9m);

        // Act
        house.Step(1000m, 9000m, Step, out var result);

        // Assert
        Assert.Equal(5000m, result.BatteryPower);
        Assert.Equal(3000m, result.GridPower);
    }

    [Fact]
    public void WhenThereIsNoBattery_ThenTheGridCoversTheRest()
    {
        // Arrange
        var house = new VirtualHouse(null, 0.5m);

        // Act
        house = house.Step(1000m, 3000m, Step, out var importing);
        house.Step(4000m, 3000m, Step, out var exporting);

        // Assert
        Assert.Equal(2000m, importing.GridPower);
        Assert.Equal(-1000m, exporting.GridPower);
        Assert.Equal(0m, importing.BatteryPower);
        Assert.Equal(0m, exporting.BatteryLevel);
    }

    [Fact]
    public void WhenTheBatteryFillsWithAPowerOfManyDigits_ThenItNeverChargesFromTheGrid()
    {
        // Arrange: 2 Wh fit into the battery, for which it takes 2 / 0.9 Wh in 30 s. That is 266.66... W, just below the surplus.
        var house = new VirtualHouse(CreateOptions(), 0.9998m);

        // Act
        house.Step(1000m, 733.33333333333m, Step, out var result);

        // Assert
        Assert.InRange(result.GridPower, -0.000000001m, 0m);
        Assert.Equal(1m, result.BatteryLevel);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhenRandomStepsRun_ThenTheEnergyBalancesExactlyAndTheGridIsNeverUsedToCharge(bool withBattery)
    {
        // Arrange
        var house = new VirtualHouse(withBattery ? CreateOptions() : null, 0.5m);
        var random = new Random(42);

        // Act & Assert
        for (var index = 0; index < 10000; index++)
        {
            var pv = random.Next(0, 12000) * 0.37m;
            var basePower = random.Next(0, 4000) * 0.51m;
            var loads = random.Next(0, 11000) * 0.29m;

            house = house.Step(pv, basePower + loads, Step, out var result);

            Assert.Equal(result.LoadPower, result.PvPower + result.GridPower + result.BatteryPower);
            Assert.Equal(pv, result.PvPower);
            Assert.True(result.BatteryPower >= 0m || result.GridPower <= 0m);
            Assert.True(result.BatteryPower <= 0m || result.GridPower >= 0m);
            Assert.InRange(result.BatteryLevel, 0m, 1m);
        }
    }

    [Fact]
    public void WhenAStepIsTaken_ThenTheOriginalHouseIsUnchangedAndCanRepeatIt()
    {
        // Arrange
        var house = new VirtualHouse(CreateOptions(), 0.5m);

        // Act
        var next = house.Step(3000m, 1000m, Step, out var first);
        house.Step(3000m, 1000m, Step, out var repeated);

        // Assert
        Assert.Equal(0.5m, house.BatteryLevel);
        Assert.True(next.BatteryLevel > 0.5m);
        Assert.Equal(first, repeated);
    }

    [Fact]
    public void WhenArgumentsAreInvalid_ThenThrows()
    {
        // Arrange
        var house = new VirtualHouse(null, 0m);

        // Act & Assert
        Assert.Throws<ArgumentOutOfRangeException>(() => house.Step(-1m, 0m, Step, out _));
        Assert.Throws<ArgumentOutOfRangeException>(() => house.Step(0m, -1m, Step, out _));
        Assert.Throws<ArgumentOutOfRangeException>(() => house.Step(0m, 0m, TimeSpan.Zero, out _));
        Assert.Throws<ArgumentOutOfRangeException>(() => house.Step(0m, 0m, -Step, out _));
        Assert.Throws<ArgumentOutOfRangeException>(() => new VirtualHouse(CreateOptions(), 1.1m));
        Assert.Throws<ArgumentOutOfRangeException>(() => new VirtualHouse(null, 1.1m));
        Assert.Throws<ArgumentOutOfRangeException>(() => new VirtualHouse(null, -0.1m));
        Assert.Throws<ArgumentOutOfRangeException>(() => new BatteryOptions(0m, 0m, 1m, 1m, 1m));
        Assert.Throws<ArgumentOutOfRangeException>(() => new BatteryOptions(1m, 0m, 1m, 1m, 0m));
    }
}
