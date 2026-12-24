using HomeBlaze.Energy.Results;
using HomeBlaze.Energy.Simulation.House;
using HomeBlaze.Energy.Surplus;
using HomeBlaze.Energy.Tariffs;
using HomeBlaze.Energy.Tests.Testing;

namespace HomeBlaze.Energy.Tests.Simulation;

/// <summary>
/// The saving on days that are simple enough to calculate by hand: the cost difference, corrected by what one house has more in its battery
/// and by what its cars are missing, both at the average import price. One kWh costs 0.30 from the grid and earns 0.10 into it. The base load is
/// 500 W, and the manager keeps 100 W back.
/// </summary>
public class SavingTests
{
    [Fact]
    public void WhenTheSunShines_ThenTheCarChargesFromItInsteadOfTheGrid()
    {
        // Arrange: a car that is there from 08:00 to 20:00 takes 22.08 kWh, and the sun gives 8 kW from 10:00 to 16:00.
        var house = CreateHouse().SetPv(10, 16, 8000).AddCar(1, 8, 20, 22080m);

        // Act
        var results = house.Run().Results;

        // Assert: without manager the car charges from 08:00 to 10:00 with 11.04 kW from the grid.
        // Import 18 h * 0.5 kW + 22.08 = 31.08 kWh, export 6 h * 7.5 kW = 45 kWh, cost 31.08 * 0.30 - 45 * 0.10 = 4.824.
        AssertTotals(31080m, 45000m, 4.824m, results.WithoutManager);

        // With manager: 8000 - 500 - 100 = 7400 W, so 10 A with 6900 W. The meter shows the sun after one step, and then the start delay of
        // 5 min begins, so from 10:05:30 it takes 22.08 / 6.9 = 3.2 h. Nothing of it is imported, and 22.08 kWh less are exported.
        // Cost 9 * 0.30 - 22.92 * 0.10 = 0.408.
        AssertTotals(9000m, 22920m, 0.408m, results.WithManager);
        var charging = results.Sessions.Single().WithManager;
        Assert.Equal((house.At(10) + Minutes(5.5), house.At(10) + Minutes(5.5 + 192)), (charging.StartedAt, charging.EndedAt));
        AssertSplit(22080m, 0m, 0m, charging.Energy);

        // Every kWh of the car costs 0.10 instead of 0.30: 22.08 * 0.20. Nothing is missing.
        AssertSaving(4.416m, 0m, 0m, results);
        Assert.Equal(4.416m, results.Saving, 9);
    }

    [Fact]
    public void WhenACloudPasses_ThenTheCarStopsAndGoesOnLater()
    {
        // Arrange: as on the sunny day, but only 3 kW from 12:00 to 14:00.
        var house = CreateHouse().SetPv(10, 12, 8000).SetPv(12, 14, 3000).SetPv(14, 16, 8000).AddCar(1, 8, 20, 22080m);

        // Act
        var results = house.Run().Results;

        // Assert: from 10:05:30 to 12:00:30 the car draws 6.9 kW for 115 min. The last 30 s are already cloudy, with an import of
        // 6900 + 500 - 3000 = 4400 W. Then it goes to its minimum of 4.14 kW and stops after 5 min, with an import of 1640 W.
        // That makes 4400 W * 30 s + 1640 W * 5 min = 36.67 + 136.67 = 173.33 Wh from the grid.
        // It got 13225 + 345 = 13570 Wh. From 14:05:30 the other 8510 Wh take 74 min.
        var charging = results.Sessions.Single().WithManager;
        Assert.Equal((house.At(10) + Minutes(5.5), house.At(14) + Minutes(5.5 + 74)), (charging.StartedAt, charging.EndedAt));
        AssertSplit(22080m - 520m / 3m, 0m, 520m / 3m, charging.Energy);

        // The car costs 0.17333 * 0.30 + 21.90667 * 0.10 = 2.24267 instead of 22.08 * 0.30 = 6.624.
        Assert.Equal(2.242666667m, charging.Cost.Total, 9);
        Assert.Equal(4.381333333m, results.Saving, 9);
    }

    [Fact]
    public void WhenTheCarLeavesEarly_ThenItsMissingEnergyReducesTheSaving()
    {
        // Arrange: it leaves at 12:05:30, after 2 h with sun.
        var house = CreateHouse().SetPv(10, 16, 8000).AddCar(1, 8, 12 + 5.5 / 60, 22080m);

        // Act
        var results = house.Run().Results;

        // Assert: it got 2 h * 6.9 kW = 13.8 of 22.08 kWh.
        Assert.Equal(8280m, results.WithManager.MissingEnergy);
        Assert.Equal(8280m, results.Sessions.Single().WithManager.MissingEnergy);
        Assert.Equal(0m, results.WithoutManager.MissingEnergy);

        // The costs differ by 22.08 * 0.30 - 13.8 * 0.10 = 5.244, but the missing 8.28 kWh have to be bought some other time for
        // 8.28 * 0.30 = 2.484. What is left are the 13.8 kWh from the sun: 13.8 * (0.30 - 0.10).
        Assert.Equal(8280m, results.MissingEnergy);
        AssertSaving(5.244m, 0m, 2.484m, results);
        Assert.Equal(2.76m, results.Saving, 9);
    }

    [Fact]
    public void WhenTheCarNeverCharges_ThenNothingIsSaved()
    {
        // Arrange: a lossless battery with 5 of 10 kWh supplies the base load of 500 W, and without sun a car for an hour with 4.14 kW.
        var house = new ConstructedHouse(2).SetBaseLoad(0, 2, 500).AddCar(1, 0, 2, 4140m, 4140m);
        house.RecordBattery(new BatteryOptions(10000m, 0m, 5000m, 5000m, 1m), initialLevel: 0.5m);

        // Act
        var results = house.Run().Results;

        // Assert: nobody buys anything. Without manager the battery gives 1 + 4.14 kWh, but after 5 kWh it is empty, so 0.14 kWh come from the
        // grid. With manager the car never charges, and the battery only gives 1 kWh.
        Assert.Equal((-5000m, -1000m), (decimal.Round(results.WithoutManager.BatteryChange, 9), decimal.Round(results.WithManager.BatteryChange, 9)));
        Assert.Equal(0.14m * 0.30m, results.WithoutManager.Cost, 9);
        Assert.Equal(0m, results.WithManager.Cost, 9);

        // The costs differ by 0.14 * 0.30 = 0.042. The 4 kWh more in the battery are worth 4 * 0.30 = 1.2, but the car is missing 4.14 kWh
        // for 4.14 * 0.30 = 1.242. So not charging saves nothing.
        AssertSaving(0.042m, 1.2m, 1.242m, results);
        Assert.Equal(0m, results.Saving, 9);
    }

    [Fact]
    public void WhenTheTariffHasTwoPrices_ThenEveryStepCostsThePriceOfItsTime()
    {
        // Arrange: 0.40 and 0.08 from 07:00 to 20:00, 0.20 and 0.05 in the night. The car charges from 06:00 to 08:00, and there is no sun.
        var house = CreateHouse().AddCar(1, 6, 9, 22080m);
        house.Options = house.Options with
        {
            Tariff = ConstructedHouse.CreateTariff(0.20m, 0.05m, new TariffWindow(AllDays, new TimeOnly(7, 0), new TimeOnly(20, 0), 0.40m, 0.08m))
        };

        // Act
        var results = house.Run().Results;

        // Assert: the base load costs 11 h * 0.5 * 0.20 + 13 h * 0.5 * 0.40 = 3.7, the car 11.04 * 0.20 + 11.04 * 0.40 = 6.624.
        Assert.Equal(10.324m, results.WithoutManager.Cost, 9);
        Assert.Equal(6.624m, results.Sessions.Single().WithoutManager.Cost.FromGrid, 9);

        // The average over the time: (11 * 0.20 + 13 * 0.40) / 24.
        Assert.Equal(7.4m / 24m, results.AverageImportPrice, 9);
    }

    [Fact]
    public void WhenTheHouseHasABattery_ThenItFillsFirstUpToThePriorityLevel()
    {
        // Arrange: a lossless battery with 2 of 10 kWh takes at most 4 kW, and from 10:00 to 16:00 there are 7.5 kW left.
        var house = CreateHouse().SetPv(10, 16, 8000).AddSession(1, 10, 20, 11040m);
        house.RecordBattery(new BatteryOptions(10000m, 0.2m, 4000m, 4000m, 1m), initialLevel: 0.2m);
        house.Configure(site: new SiteOptions { PriorityLevel = 0.399m, MaximumBatteryChargePower = 4000m });

        // Act
        var charging = house.Run().Results.Sessions.Single().WithManager;

        // Assert: below 0.399, 7500 - 100 - 4000 = 3400 W are left for the car, which is not enough. The 1.99 kWh up to there take 29.85 min.
        // From 10:30 on the car may take the power of the battery, so it starts 5 min later.
        Assert.Equal(house.At(10.5) + Minutes(5), charging.StartedAt);
        AssertSplit(11040m, 0m, 0m, charging.Energy);
    }

    private const TariffDays AllDays = TariffDays.Weekday | TariffDays.Saturday | TariffDays.SundayAndHoliday;

    private static ConstructedHouse CreateHouse() => new ConstructedHouse(24).SetBaseLoad(0, 24, 500);

    private static TimeSpan Minutes(double minutes) => TimeSpan.FromMinutes(minutes);

    private static void AssertTotals(decimal importedEnergy, decimal exportedEnergy, decimal cost, EnergyTotals totals)
    {
        Assert.Equal(importedEnergy, totals.ImportedEnergy, 6);
        Assert.Equal(exportedEnergy, totals.ExportedEnergy, 6);
        Assert.Equal(cost, totals.Cost, 9);
    }

    private static void AssertSaving(decimal costDifference, decimal batteryValue, decimal missingEnergyValue, SimulationComparison results)
    {
        Assert.Equal(costDifference, results.CostDifference, 9);
        Assert.Equal(batteryValue, results.BatteryValue, 9);
        Assert.Equal(missingEnergyValue, results.MissingEnergyValue, 9);
    }

    private static void AssertSplit(decimal fromPv, decimal fromBattery, decimal fromGrid, EnergySplit energy)
    {
        Assert.Equal(fromPv, energy.FromPv, 6);
        Assert.Equal(fromBattery, energy.FromBattery, 6);
        Assert.Equal(fromGrid, energy.FromGrid, 6);
    }
}
