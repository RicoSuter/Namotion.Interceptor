using HomeBlaze.Energy.Simulation.House;

namespace HomeBlaze.Energy.Tests.Simulation.House;

public class BatteryModelTests
{
    private static readonly TimeSpan Hour = TimeSpan.FromHours(1);

    private static BatteryModel CreateBattery(decimal energy, decimal reserveLevel = 0m, decimal efficiency = 0.81m) =>
        new(new BatteryOptions(10000m, reserveLevel, 5000m, 5000m, efficiency), energy);

    [Fact]
    public void WhenCharging_ThenStoredEnergyIsChargedEnergyTimesSquareRootOfEfficiency()
    {
        // Arrange
        var battery = CreateBattery(0m);

        // Act
        var result = battery.Step(1000m, Hour, out var power);

        // Assert
        Assert.Equal(900m, result.Energy);
        Assert.Equal(-1000m, power);
    }

    [Fact]
    public void WhenDischarging_ThenDeliveredEnergyIsWithdrawnEnergyTimesSquareRootOfEfficiency()
    {
        // Arrange
        var battery = CreateBattery(5000m);

        // Act
        var result = battery.Step(-810m, Hour, out var power);

        // Assert
        Assert.Equal(4100m, result.Energy);
        Assert.Equal(810m, power);
    }

    [Fact]
    public void WhenCharging_ThenPowerIsLimitedToTheMaximumChargePower()
    {
        // Act
        var result = CreateBattery(0m).Step(8000m, Hour, out var power);

        // Assert
        Assert.Equal(-5000m, power);
        Assert.Equal(4500m, result.Energy);
    }

    [Fact]
    public void WhenDischarging_ThenPowerIsLimitedToTheMaximumDischargePower()
    {
        // Act
        var result = CreateBattery(9000m).Step(-8000m, TimeSpan.FromMinutes(6), out var power);

        // Assert
        Assert.Equal(5000m, power);
        Assert.Equal(9000m - 5000m * 0.1m / 0.9m, result.Energy, 9);
    }

    [Fact]
    public void WhenTheBatteryFillsWithinAStep_ThenTheAveragePowerIsLowerAndNoEnergyIsInvented()
    {
        // Arrange
        var battery = CreateBattery(9900m);

        // Act
        var result = battery.Step(3000m, Hour, out var power);

        // Assert
        Assert.Equal(10000m, result.Energy);
        Assert.Equal(-100m / 0.9m, power, 9);
        Assert.Equal(1m, result.Level);
    }

    [Fact]
    public void WhenTheBatteryIsFull_ThenItDoesNotCharge()
    {
        // Act
        var result = CreateBattery(10000m).Step(3000m, Hour, out var power);

        // Assert
        Assert.Equal(0m, power);
        Assert.Equal(10000m, result.Energy);
    }

    [Fact]
    public void WhenTheBatteryReachesTheReserveWithinAStep_ThenTheAveragePowerIsLowerAndNoEnergyIsInvented()
    {
        // Arrange
        var battery = CreateBattery(2100m, reserveLevel: 0.2m);

        // Act
        var result = battery.Step(-3000m, Hour, out var power);

        // Assert
        Assert.Equal(2000m, result.Energy);
        Assert.Equal(100m * 0.9m, power, 9);
    }

    [Fact]
    public void WhenTheBatteryIsAtTheReserve_ThenItDoesNotDischarge()
    {
        // Act
        var result = CreateBattery(2000m, reserveLevel: 0.2m).Step(-3000m, Hour, out var power);

        // Assert
        Assert.Equal(0m, power);
        Assert.Equal(2000m, result.Energy);
    }

    [Fact]
    public void WhenTheBatteryIsBelowTheReserve_ThenItDoesNotDischargeAndKeepsItsEnergy()
    {
        // Act
        var result = CreateBattery(500m, reserveLevel: 0.2m).Step(-3000m, Hour, out var power);

        // Assert
        Assert.Equal(0m, power);
        Assert.Equal(500m, result.Energy);
    }

    [Fact]
    public void WhenThereIsNoSurplus_ThenNothingChanges()
    {
        // Arrange
        var battery = CreateBattery(5000m);

        // Act
        var result = battery.Step(0m, Hour, out var power);

        // Assert
        Assert.Equal(battery, result);
        Assert.Equal(0m, power);
    }

    [Fact]
    public void WhenTheBatteryCharges_ThenLevelIsEnergyOverCapacity()
    {
        // Act
        var result = CreateBattery(0m).Step(1000m, Hour, out _);

        // Assert
        Assert.Equal(0.09m, result.Level);
    }

    [Fact]
    public void WhenStepsAlternate_ThenTheStoredEnergyIsExactlyWhatCameInMinusTheLosses()
    {
        // Arrange: the reserve is 2000 Wh, and 0.81 loses a tenth in each direction.
        var battery = CreateBattery(5000m, reserveLevel: 0.2m);
        var random = new Random(7);
        var expected = battery.Energy;
        var duration = TimeSpan.FromSeconds(30);
        var (wasFull, wasEmpty) = (false, false);

        // Act & Assert
        for (var index = 0; index < 10000; index++)
        {
            // Changes the direction every four hours, so that the battery gets full and empty.
            var direction = index / 480 % 2 == 0 ? 1 : -1;
            battery = battery.Step(direction * random.Next(-2000, 8000), duration, out var power);
            var energy = power / 120m;
            expected -= power > 0m ? energy / 0.9m : energy * 0.9m;

            Assert.Equal(expected, battery.Energy, 15);
            Assert.InRange(battery.Energy, 2000m, 10000m);
            wasFull |= battery.Energy == 10000m;
            wasEmpty |= battery.Energy == 2000m;
        }

        Assert.True(wasFull && wasEmpty);
    }

    [Fact]
    public void WhenTheReserveIsTheWholeCapacity_ThenItChargesButNeverDischarges()
    {
        // Arrange
        var battery = CreateBattery(9000m, reserveLevel: 1m);

        // Act
        var discharged = battery.Step(-3000m, Hour, out var dischargePower);
        var charged = battery.Step(1000m, Hour, out var chargePower);

        // Assert
        Assert.Equal((0m, 9000m), (dischargePower, discharged.Energy));
        Assert.Equal((-1000m, 9900m), (chargePower, charged.Energy));
    }

    [Fact]
    public void WhenTheEfficiencyIsOne_ThenNothingIsLost()
    {
        // Act
        var charged = CreateBattery(5000m, efficiency: 1m).Step(1000m, Hour, out _);
        var discharged = charged.Step(-1000m, Hour, out var power);

        // Assert
        Assert.Equal(6000m, charged.Energy);
        Assert.Equal((1000m, 5000m), (power, discharged.Energy));
    }

    [Fact]
    public void WhenTheEnergyIsAboveTheCapacity_ThenItDoesNotChargeAndCanDischarge()
    {
        // Arrange
        var battery = CreateBattery(10500m);

        // Act
        var charged = battery.Step(1000m, Hour, out var chargePower);
        var discharged = battery.Step(-900m, Hour, out var dischargePower);

        // Assert
        Assert.Equal((0m, 10500m), (chargePower, charged.Energy));
        Assert.Equal((900m, 9500m), (dischargePower, discharged.Energy));
    }

    [Fact]
    public void WhenTheMaximumPowersAreZero_ThenNothingChanges()
    {
        // Arrange
        var battery = new BatteryModel(new BatteryOptions(10000m, 0m, 0m, 0m, 0.81m), 5000m);

        // Act
        var charged = battery.Step(1000m, Hour, out var chargePower);
        var discharged = battery.Step(-1000m, Hour, out var dischargePower);

        // Assert
        Assert.Equal((0m, 5000m), (chargePower, charged.Energy));
        Assert.Equal((0m, 5000m), (dischargePower, discharged.Energy));
    }

    [Fact]
    public void WhenArgumentsAreInvalid_ThenThrows()
    {
        // Arrange
        var battery = CreateBattery(5000m);

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => new BatteryModel(null!, 0m));
        Assert.Throws<ArgumentOutOfRangeException>(() => CreateBattery(-1m));
        Assert.Throws<ArgumentOutOfRangeException>(() => battery.Step(1000m, TimeSpan.Zero, out _));
        Assert.Throws<ArgumentOutOfRangeException>(() => battery.Step(0m, -Hour, out _));
    }
}
