using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Results;
using HomeBlaze.Energy.Simulation;
using HomeBlaze.Energy.Simulation.House;
using HomeBlaze.Energy.Tests.Testing;

namespace HomeBlaze.Energy.Tests.Simulation;

/// <summary>
/// What cars, circuits and battery do in the simulated houses.
/// </summary>
public class SimulatedHouseTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhenTheRecordedCarChargedAtOnce_ThenTheSimulationWithoutManagerEqualsIt(bool hasBattery)
    {
        // Arrange
        var house = new ConstructedHouse(24)
            .SetBaseLoad(0, 24, 431.7).SetBaseLoad(11, 12, 2907.3)
            .SetPv(7, 10, 1803.1).SetPv(10, 16, 7411.9).SetPv(16, 19, 950.3)
            .AddCar(1, 13, 20.5, 34225m, 7400m);

        if (hasBattery)
        {
            house.RecordBattery(new BatteryOptions(10000m, 0.1m, 5000m, 5000m, 0.9m), initialLevel: 0.3m);
        }

        // Act
        var results = house.Run().Results;

        // Assert
        AssertWithin(1m, results.Real.ImportedEnergy, results.WithoutManager.ImportedEnergy);
        AssertWithin(1m, results.Real.ExportedEnergy, results.WithoutManager.ExportedEnergy);
        AssertWithin(1m, results.Real.BatteryChange, results.WithoutManager.BatteryChange);
        AssertWithin(1m, 34225m, results.Real.Loads.Single().Energy.Total);
        AssertWithin(1m, results.Real.Loads.Single().Energy.FromPv, results.WithoutManager.Loads.Single().Energy.FromPv);
        AssertWithin(1m, results.Real.Loads.Single().Energy.FromBattery, results.WithoutManager.Loads.Single().Energy.FromBattery);
        AssertWithin(0.001m, 0m, ModelDeviation.Create(results).ImportedEnergy);
        AssertWithin(0.001m, 0m, ModelDeviation.Create(results).ExportedEnergy);
        AssertWithin(0.001m, 0m, ModelDeviation.Create(results).Cost);

        var session = results.Sessions.Single();
        Assert.Equal((session.Real.StartedAt, session.Real.EndedAt), (session.WithoutManager.StartedAt, session.WithoutManager.EndedAt));
        Assert.Equal(hasBattery, results.Real.Loads.Single().Energy.FromBattery > 1000m);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhenTwoCarsShareACircuitWithoutManager_ThenTheyShareItEvenlyUntilOneIsFull(bool isEnforcedByDevices)
    {
        // Arrange
        var house = new ConstructedHouse(12, chargerCount: 2)
            .AddSession(1, 8, 11, 11040m).AddSession(2, 8.5, 11, 11040m)
            .ShareCircuit(16m, isEnforcedByDevices);

        // Act
        var results = house.Run().Results;

        // Assert: the first car gets 5.52 kWh alone until 08:30 and the rest with 5.52 kW until 09:30. Until then the second car has 5.52 kWh,
        // and the rest takes it half an hour with the whole circuit.
        Assert.Equal((house.At(8), house.At(9.5)), GetTimes(results.Sessions[0].WithoutManager));
        Assert.Equal((house.At(8.5), house.At(10)), GetTimes(results.Sessions[1].WithoutManager));
        Assert.Equal(0m, results.WithoutManager.MissingEnergy);
    }

    [Fact]
    public void WhenACarDrawsLessThanItsPartOfTheCircuit_ThenTheOtherGetsTheRest()
    {
        // Arrange: the first car draws 4 kW, which leaves 7.04 of 11.04 kW.
        var house = new ConstructedHouse(12, chargerCount: 2)
            .AddSession(1, 8, 11, 8000m, 4000m).AddSession(2, 8, 11, 14080m)
            .ShareCircuit(16m, isEnforcedByDevices: true);

        // Act
        var results = house.Run().Results;

        // Assert
        Assert.Equal((house.At(8), house.At(10)), GetTimes(results.Sessions[0].WithoutManager));
        Assert.Equal((house.At(8), house.At(10)), GetTimes(results.Sessions[1].WithoutManager));
    }

    [Fact]
    public void WhenThreeCarsDoNotFitTheCircuit_ThenTheLastOneWaits()
    {
        // Arrange: 16 A are enough for two cars with 6 A each.
        var house = new ConstructedHouse(12, chargerCount: 3)
            .AddSession(1, 9, 12, 5520m).AddSession(2, 8, 12, 11040m).AddSession(3, 8.5, 12, 5520m)
            .ShareCircuit(16m, isEnforcedByDevices: true);

        // Act
        var sessions = house.Run().Results.Sessions;

        // Assert: car 2 charges alone until 08:30, then both charge with 5.52 kW and are full at 09:30. Then car 1 takes half an hour.
        Assert.Equal((house.At(8), house.At(9.5)), GetTimes(sessions[0].WithoutManager));
        Assert.Equal((house.At(8.5), house.At(9.5)), GetTimes(sessions[1].WithoutManager));
        Assert.Equal((house.At(9.5), house.At(10)), GetTimes(sessions[2].WithoutManager));
    }

    [Fact]
    public void WhenTheManagerLetsCarsRunByThemselves_ThenTheDevicesStillKeepTheirCircuit()
    {
        // Arrange
        var house = new ConstructedHouse(12, chargerCount: 2)
            .AddSession(1, 8, 11, 11040m).AddSession(2, 8, 11, 11040m)
            .ShareCircuit(16m, isEnforcedByDevices: true)
            .ChangeLoad(1, load => load with { Mode = FlexibleLoadMode.Normal })
            .ChangeLoad(2, load => load with { Mode = FlexibleLoadMode.Fast });

        // Act
        var sessions = house.Run().Results.Sessions;

        // Assert: 22.08 kWh take 2 h with 11.04 kW.
        Assert.All(sessions, session => Assert.Equal((house.At(8), house.At(10)), GetTimes(session.WithManager)));
    }

    [Fact]
    public void WhenTheCarTakesLessThanTheMinimumOfTheCharger_ThenItChargesWithWhatItTakes()
    {
        // Arrange: a one-phase car at a three-phase charger, and enough sun.
        var house = new ConstructedHouse(12).SetPv(0, 12, 9000).AddSession(1, 2, 12, 3680m, 3680m);

        // Act
        var session = house.Run().Results.Sessions.Single();

        // Assert
        Assert.Equal((house.At(2), house.At(3)), GetTimes(session.WithoutManager));
        Assert.Equal((house.At(2) + TimeSpan.FromMinutes(5), house.At(3) + TimeSpan.FromMinutes(5)), GetTimes(session.WithManager));
    }

    [Theory]
    [InlineData(3, 5.5)]
    [InlineData(3.5, 9.5)]
    public void WhenThereIsAGap_ThenTheSurplusBeforeItOnlyCountsWhenItIsShort(double gapMinutes, double expectedMinutes)
    {
        // Arrange: the sun shines from 10:00, so the car starts at 10:05:30 without a gap. After the long gap from 10:01 to 10:04:30 the
        // start delay of 5 min begins again.
        var gapStart = 10 + 1 / 60d;
        var house = new ConstructedHouse(14).SetPv(10, 14, 8000).AddSession(1, 8, 14, 6900m).SetGap(gapStart, gapStart + gapMinutes / 60);

        // Act
        var charging = house.Run().Results.Sessions.Single().WithManager;

        // Assert
        Assert.Equal(house.At(10) + TimeSpan.FromMinutes(expectedMinutes), charging.StartedAt);
    }

    [Fact]
    public void WhenStepsAreNotCovered_ThenTheyCountInNoVariant()
    {
        // Arrange: 3 of 12 h are missing, while the car is plugged in and could charge.
        var house = new ConstructedHouse(12).SetBaseLoad(0, 12, 1000).AddSession(1, 4, 10, 22080m, coveredShare: 0.5m).SetGap(5, 8);

        // Act
        var results = house.Run().Results;

        // Assert
        Assert.Equal(0.75m, results.CoveredShare);
        Assert.Equal(0.75m, results.Days.Single().CoveredShare);
        Assert.Equal(9000m, results.Real.ImportedEnergy, 6);
        Assert.Equal(9000m + 22080m, results.WithoutManager.ImportedEnergy, 6);
        Assert.Equal(9000m, results.WithManager.ImportedEnergy, 6);
        Assert.Equal((house.At(4), house.At(9)), GetTimes(results.Sessions.Single().WithoutManager));
        Assert.True(results.Sessions.Single().IsIncomplete);
    }

    [Fact]
    public void WhenTheRealBatteryChangesDuringAGap_ThenItCountsInNoVariant()
    {
        // Arrange: the battery loses 1 kWh in the second hour, 3 kWh in the gap of the third one and 0.5 kWh in the last one.
        var battery = new BatteryOptions(10000m, 0m, 5000m, 5000m, 1m);
        var house = new ConstructedHouse(4).SetBaseLoad(0, 1, 0).SetBaseLoad(1, 2, 1000).SetBaseLoad(3, 4, 500).Configure(battery: battery)
            .SetBattery(0, 1, 0, 0.8).SetBattery(1, 2, 1000, 0.7).SetBattery(2, 3, 3000, 0.5).SetBattery(3, 3.5, 500, 0.4).SetBattery(3.5, 4, 500, 0.35)
            .SetGap(2, 3);

        // Act
        var results = house.Run().Results;

        // Assert: the recorded level is 0.8, then 0.7 until the gap, and 0.4, then 0.35 after it.
        Assert.Equal(-1500m, results.Real.BatteryChange, 6);
        Assert.Equal(-1500m, results.WithoutManager.BatteryChange, 6);
    }

    [Fact]
    public void WhenAnotherCarArrivesDuringAGap_ThenItDoesNotTakeOverTheDecisionsOfTheLast()
    {
        // Arrange: the first car charges when the gap begins, and the second one is there when it ends.
        var house = new ConstructedHouse(14)
            .SetPv(8, 14, 8000).AddSession(1, 8, 10.5, 50000m).AddSession(1, 10.6, 14, 6900m).SetGap(10, 11);

        // Act
        var sessions = house.Run().Results.Sessions;

        // Assert
        Assert.Equal(house.At(10), sessions[0].WithManager.EndedAt);
        Assert.Equal(house.At(11) + TimeSpan.FromMinutes(5), sessions[1].WithManager.StartedAt);
    }

    [Fact]
    public void WhenARunEnds_ThenItTellsWhatEveryLoadDoesNow()
    {
        // Arrange
        var house = new ConstructedHouse(12, chargerCount: 2).SetPv(10, 12, 8000).AddSession(2, 8, null, 50000m);

        // Act
        var loads = house.Run().Loads;

        // Assert
        Assert.Equal(
            [
                new SimulatedLoadStatus("Car 1", 0m, new LoadReason(LoadReasonKind.NotReady)),
                new SimulatedLoadStatus("Car 2", 7590m, new LoadReason(LoadReasonKind.OnSurplus))
            ],
            loads.ToArray());
    }

    [Fact]
    public void WhenNothingIsCovered_ThenThereAreEmptyResults()
    {
        // Arrange
        var house = new ConstructedHouse(2).AddSession(1, 1, null, 0m, 0m, coveredShare: 0m).SetGap(0, 2);

        // Act
        var update = house.Run();

        // Assert
        Assert.Equal((0m, 0m, 0m), (update.Results.CoveredShare, update.Results.Saving, update.Results.AverageImportPrice));
        Assert.Null(update.Results.Real.SelfConsumption);
        Assert.Empty(update.Loads);
    }

    [Fact]
    public void WhenTheChargerReportsSlightlyLessThanZero_ThenItCountsAsZero()
    {
        // Arrange
        var house = new ConstructedHouse(2).SetChargingPower(1, 0, 2, -3).AddSession(1, 0, 2, -6m, 0m);

        // Act
        var results = house.Run().Results;

        // Assert
        Assert.Equal((0m, 0m), (results.Real.Loads.Single().Energy.Total, results.WithManager.MissingEnergy));
    }

    private static (DateTimeOffset? StartedAt, DateTimeOffset? EndedAt) GetTimes(SessionCharging charging) => (charging.StartedAt, charging.EndedAt);

    private static void AssertWithin(decimal tolerance, decimal expected, decimal actual) =>
        Assert.InRange(actual, expected - tolerance, expected + tolerance);
}
