using HomeBlaze.Energy.Simulation.House;
using HomeBlaze.Energy.Tests.Testing;

namespace HomeBlaze.Energy.Tests.Results;

/// <summary>
/// The results on constructed days. One kWh costs 0.30 from the grid and earns 0.10 into it.
/// </summary>
public class SimulationResultsTests
{
    [Fact]
    public void WhenACarChargesFromAllSources_ThenEachCostsItsOwnPrice()
    {
        // Arrange: one hour with a car of 4140 W, 2000 W from the sun, 500 W base load and a lossless battery that gives 1000 W.
        var house = new ConstructedHouse(1).SetBaseLoad(0, 1, 500).SetPv(0, 1, 2000).AddCar(1, 0, 1, 4140m, 4140m);
        house.RecordBattery(new BatteryOptions(10000m, 0m, 5000m, 1000m, 1m), initialLevel: 0.5m);

        // Act
        var results = house.Run().Results;

        // Assert: the house itself takes 500 W of the sun, so 1500 Wh are left for the car, and the grid gives the remaining 1640 Wh.
        // The sun would have earned 1.5 * 0.10, the battery costs 1 * 0.30 and the grid 1.64 * 0.30.
        foreach (var charging in new[] { results.Sessions.Single().Real, results.Sessions.Single().WithoutManager })
        {
            AssertEnergy(1500m, 1000m, 1640m, charging.Energy);
            Assert.Equal(0.15m, charging.Cost.FromPv, 9);
            Assert.Equal(0.3m, charging.Cost.FromBattery, 9);
            Assert.Equal(0.492m, charging.Cost.FromGrid, 9);
            Assert.Equal(0.942m, charging.Cost.Total, 9);
        }

        AssertEnergy(1500m, 1000m, 1640m, results.Real.Loads.Single().Energy);
        Assert.Equal(-1000m, results.WithoutManager.BatteryChange, 6);

        // The recording begins with the average level of the first step, so up to one step with 8.3 Wh is not known.
        Assert.InRange(results.Real.BatteryChange, -1000m, -991m);
    }

    [Theory]
    [InlineData(2026, 10, 25, 25)]
    [InlineData(2026, 3, 29, 23)]
    public void WhenTheClockChanges_ThenTheDayHasItsRealLength(int year, int month, int day, int hours)
    {
        // Arrange: the day with the clock change and the one after it, from local midnight.
        var timeZone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Zurich");
        var midnight = new DateTime(year, month, day, 0, 0, 0, DateTimeKind.Unspecified);
        var house = new ConstructedHouse(hours + 24) { Start = new DateTimeOffset(midnight, timeZone.GetUtcOffset(midnight)).ToUniversalTime() }
            .SetBaseLoad(0, hours + 24, 1000);
        house.Options = house.Options with { TimeZone = timeZone };

        // Act
        var days = house.Run().Results.Days;

        // Assert
        Assert.Equal([new DateOnly(year, month, day), new DateOnly(year, month, day + 1)], days.Select(result => result.Date));
        Assert.Equal([hours * 1000m, 24000m], days.Select(result => decimal.Round(result.Real.ImportedEnergy, 6)));
        Assert.All(days, result => Assert.Equal(1m, result.CoveredShare));
    }

    [Fact]
    public void WhenACarStaysOverMidnight_ThenItsMissingEnergyCountsOnItsLastDay()
    {
        // Arrange: the first car leaves exactly at midnight and the second one in the morning. Without sun, none of them gets anything.
        var house = new ConstructedHouse(48, chargerCount: 2)
            .AddSession(1, 20, 24, 5000m).AddSession(2, 20, 30, 7000m);

        // Act
        var days = house.Run().Results.Days;

        // Assert
        Assert.Equal([5000m, 7000m], days.Select(day => day.WithManager.MissingEnergy));
        Assert.Equal([0m, 7000m], days.Select(day => day.WithManager.Loads[1].MissingEnergy));
        Assert.All(days, day => Assert.Equal(0m, day.Real.MissingEnergy + day.WithoutManager.MissingEnergy));
    }

    [Fact]
    public void WhenPvIsExported_ThenTheRestIsSelfConsumption()
    {
        // Arrange: 2 of 8 kWh are used in the house.
        var house = new ConstructedHouse(4).SetPv(0, 4, 2000).SetBaseLoad(0, 4, 500);

        // Act
        var results = house.Run().Results;

        // Assert
        Assert.Equal((8000m, 0.25m), (decimal.Round(results.Real.PvEnergy, 6), decimal.Round(results.Real.SelfConsumption!.Value, 9)));
    }

    [Fact]
    public void WhenTheSimulationDiffersFromReality_ThenTheDeviationIsAShareOfTheRealValue()
    {
        // Arrange: the car charged at noon from the sun, and the simulation lets it charge in the night.
        var house = new ConstructedHouse(24).SetPv(12, 13, 4140)
            .SetChargingPower(1, 12, 13, 4140).AddSession(1, 2, 14, 4140m, 4140m)
            .SetBaseLoad(0, 2, 1000);

        // Act
        var results = house.Run().Results;

        // Assert: really 2 kWh were imported and nothing exported. Simulated are 2 + 4.14 kWh import and 4.14 kWh export.
        Assert.Equal(2.07m, ModelDeviation.Create(results).ImportedEnergy, 9);

        // 6.14 * 0.30 - 4.14 * 0.10 = 1.428 instead of 0.60.
        Assert.Equal(1.38m, ModelDeviation.Create(results).Cost, 9);
    }

    [Fact]
    public void WhenTheHouseEarnsMoney_ThenAHigherCostIsStillAPositiveDeviation()
    {
        // Arrange: 10 kWh of sun were exported, and an unknown consumer took 1 kWh of it.
        var house = new ConstructedHouse(10).SetPv(0, 10, 1000);

        // Act: the grid meter shows 100 W less export than the simulation.
        var deviation = ModelDeviation.Create(house.Run(gridError: 100).Results);

        // Assert: the simulation earns 1.00 instead of 0.90.
        Assert.Equal(1m / 9m, deviation.ExportedEnergy, 9);
        Assert.Equal(-1m / 9m, deviation.Cost, 9);
    }

    [Fact]
    public void WhenTheRealBatteryGaveMore_ThenTheSimulationIsNotMoreExpensive()
    {
        // Arrange: 5 kWh for the house, of which the real battery gave 1 kWh and the simulated one can give nothing.
        var house = new ConstructedHouse(5).SetBaseLoad(0, 5, 1000)
            .SetBattery(0, 1, 0, 0.5).SetBattery(1, 2, 1000, 0.4).SetBattery(2, 5, 0, 0.4);
        house.Configure(battery: new BatteryOptions(10000m, 0m, 5000m, 0m, 1m));

        // Act
        var results = house.Run().Results;

        // Assert: the simulation imports 5 kWh instead of 4 kWh for 0.30 more, and has 1 kWh for 0.30 more in its battery.
        Assert.Equal(0.25m, ModelDeviation.Create(results).ImportedEnergy, 9);
        Assert.Equal(0m, ModelDeviation.Create(results).Cost, 9);
    }

    [Fact]
    public void WhenValuesWereNegative_ThenTheirEnergyIsAShareOfWhatIsLeft()
    {
        // Arrange: 1 of 10 h with -500 W base load and 2 of 10 h with -100 W PV.
        var house = new ConstructedHouse(10)
            .SetBaseLoad(0, 9, 1000).SetBaseLoad(9, 10, -500).SetPv(0, 8, 2000).SetPv(8, 10, -100).AddCar(1, 1, 2, 1000m, 1000m);

        // Act
        var results = house.Run().Results;

        // Assert: 0.5 of 9 + 1 kWh consumption, and 0.2 of 16 kWh PV.
        Assert.Equal((0.05m, 0.0125m), (decimal.Round(results.NegativeConsumption, 9), decimal.Round(results.NegativePvEnergy, 9)));
    }

    [Fact]
    public void WhenAllValuesWereNegative_ThenTheShareIsOne()
    {
        // Act
        var results = new ConstructedHouse(1).SetBaseLoad(0, 1, -500).SetPv(0, 1, -500).Run().Results;

        // Assert
        Assert.Equal((1m, 1m), (results.NegativeConsumption, results.NegativePvEnergy));
    }

    [Theory]
    [InlineData(0.9, false)]
    [InlineData(0.89, true)]
    public void WhenASessionIsNotCovered_ThenItIsIncomplete(double coveredShare, bool expected)
    {
        // Arrange
        var house = new ConstructedHouse(2).AddSession(1, 0, 1, 1000m, coveredShare: (decimal)coveredShare);

        // Act
        var session = house.Run().Results.Sessions.Single();

        // Assert
        Assert.Equal(expected, session.IsIncomplete);
    }

    [Fact]
    public void WhenTheCarStillChargesAtTheEnd_ThenItsChargingHasNoEnd()
    {
        // Arrange
        var house = new ConstructedHouse(4).SetChargingPower(1, 1, 4, 11040).AddSession(1, 1, null, 33120m);

        // Act
        var session = house.Run().Results.Sessions.Single();

        // Assert
        Assert.Equal((house.At(1), null), (session.Real.StartedAt, session.Real.EndedAt));
        Assert.Equal((house.At(1), null), (session.WithoutManager.StartedAt, session.WithoutManager.EndedAt));
        Assert.Equal((null, null), (session.WithManager.StartedAt, session.WithManager.EndedAt));
        Assert.Null(session.UnpluggedAt);
    }

    private static void AssertEnergy(decimal fromPv, decimal fromBattery, decimal fromGrid, EnergySplit energy)
    {
        Assert.Equal(fromPv, energy.FromPv, 6);
        Assert.Equal(fromBattery, energy.FromBattery, 6);
        Assert.Equal(fromGrid, energy.FromGrid, 6);
    }
}
