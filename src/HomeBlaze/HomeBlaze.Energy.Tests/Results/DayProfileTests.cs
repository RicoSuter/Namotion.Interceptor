using HomeBlaze.Energy.Results;
using HomeBlaze.Energy.Results.Profiles;
using HomeBlaze.Energy.Simulation.House;
using HomeBlaze.Energy.Tests.Testing;

namespace HomeBlaze.Energy.Tests.Results;

public class DayProfileTests
{
    private const double Minute = 1d / 60d;

    [Fact]
    public void WhenADayIsSimulated_ThenEveryVariantHasItsOwnProfile()
    {
        // Arrange: the car charges at once from 07:00, and with the manager from 10:00 with 6900 W.
        var house = new ConstructedHouse(24).SetBaseLoad(0, 24, 500).SetPv(10, 16, 8000).AddCar(1, 7, 19, 11040m);

        // Act
        var profile = Assert.Single(house.Run().Results.DayProfiles);

        // Assert
        Assert.Equal((new DateOnly(2026, 6, 15), house.Start), (profile.Date, profile.Start));
        Assert.Equal((288, 288), (profile.PvPower.Length, profile.BaseLoad.Length));
        Assert.Equal((0f, 8000f, 500f), (profile.PvPower[At(9.5)], profile.PvPower[At(12)], profile.BaseLoad[At(12)]));
        Assert.Equal((11040f, 0f), (GetCarPower(profile.Real, 7.5), GetCarPower(profile.Real, 10.5)));
        Assert.Equal((0f, 6900f), (GetCarPower(profile.WithManager, 7.5), GetCarPower(profile.WithManager, 10.5)));
    }

    [Fact]
    public void WhenTheHouseHasABattery_ThenItsLevelInEveryVariantIsKept()
    {
        // Arrange: the real battery is half full and idle, the simulated one gives what the house needs.
        var house = new ConstructedHouse(2).SetBaseLoad(0, 2, 1000).SetBattery(0, 2, 0, 0.5);
        house.Configure(battery: new BatteryOptions(10000m, 0m, 5000m, 5000m, 1m));

        // Act
        var profile = house.Run().Results.DayProfiles.Single();

        // Assert: after an hour and half of the interval, 1 kWh and 46 Wh are gone.
        Assert.Equal(0.5f, profile.Real.BatteryLevel[12]);
        Assert.Equal(0.3954f, profile.WithManager.BatteryLevel[12], 0.0001f);
    }

    [Fact]
    public void WhenValuesChangeOrAreMissingWithinAnInterval_ThenItHasTheAverageOfTheCoveredTime()
    {
        // Arrange: from 01:00 on, 2 min with 4000 W and 3 min without, then 4 min missing and 1 min with 3000 W, then nothing for 5 min.
        var house = new ConstructedHouse(2)
            .SetPv(1, 1 + 2 * Minute, 4000)
            .SetPv(1 + 5 * Minute, 1 + 10 * Minute, 3000)
            .SetGap(1 + 5 * Minute, 1 + 9 * Minute)
            .SetGap(1 + 10 * Minute, 1 + 15 * Minute);

        // Act
        var profile = house.Run().Results.DayProfiles.Single();

        // Assert
        Assert.Equal([1600f, 3000f, float.NaN, 0f], profile.PvPower[12..16].ToArray());
        Assert.Equal([0f, 0f, float.NaN, 0f], profile.WithManager.Loads.Single().Power[12..16].ToArray());
    }

    [Fact]
    public void WhenTheSimulationStartsAndEndsDuringTheDay_ThenTheProfileCoversOnlyThisTime()
    {
        // Arrange: from 10:02:30 to 11:06:30. Nothing is recorded in the first hour.
        var house = new ConstructedHouse(64 * Minute) { Start = new DateTimeOffset(2026, 6, 15, 10, 2, 30, TimeSpan.Zero) }
            .SetBaseLoad(0, 64 * Minute, 700).SetGap(0, 1);

        // Act
        var profile = house.Run().Results.DayProfiles.Single();

        // Assert
        Assert.Equal(new DateTimeOffset(2026, 6, 15, 10, 0, 0, TimeSpan.Zero), profile.Start);
        Assert.Equal([.. Enumerable.Repeat(float.NaN, 12), 700f, 700f], profile.BaseLoad.ToArray());
    }

    [Theory]
    [InlineData(2026, 10, 25, 25)]
    [InlineData(2026, 3, 29, 23)]
    public void WhenTheClockChanges_ThenTheProfileHasTheRealLengthOfTheDay(int year, int month, int day, int hours)
    {
        // Arrange
        var timeZone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Zurich");
        var midnight = new DateTime(year, month, day, 0, 0, 0, DateTimeKind.Unspecified);
        var start = new DateTimeOffset(midnight, timeZone.GetUtcOffset(midnight)).ToUniversalTime();
        var house = new ConstructedHouse(hours + 24) { Start = start };
        house.Options = house.Options with { TimeZone = timeZone };

        // Act
        var profiles = house.Run().Results.DayProfiles;

        // Assert
        Assert.Equal([(start, hours * 12), (start.AddHours(hours), 288)], profiles.Select(profile => (profile.Start, profile.PvPower.Length)));
    }

    [Fact]
    public void WhenDaysAreSimulated_ThenTheirProfilesContainTheirEnergy()
    {
        // Arrange: two cars at a battery, over midnight and with changing sun.
        var house = new ConstructedHouse(48, chargerCount: 2)
            .SetBaseLoad(0, 48, 600).SetPv(8, 12, 9000).SetPv(12, 12.5, 3000).SetPv(13, 17, 7000).SetPv(33, 41, 5000)
            .AddCar(1, 7, 31, 30000m).AddCar(2, 15, 46, 25000m);
        house.RecordBattery(new BatteryOptions(10000m, 0.1m, 5000m, 5000m, 0.9m), initialLevel: 0.4m);

        // Act
        var results = house.Run().Results;

        // Assert
        Assert.Equal([288, 288], results.DayProfiles.Select(profile => profile.PvPower.Length));
        foreach (var (day, profile) in results.Days.Zip(results.DayProfiles))
        {
            AssertEnergy(day.Real, profile, profile.Real);
            AssertEnergy(day.WithManager, profile, profile.WithManager);
        }
    }

    private static void AssertEnergy(EnergyTotals totals, DayProfile day, VariantProfile variant)
    {
        Assert.Equal((double)totals.PvEnergy, GetEnergy(day.PvPower), 1d);
        Assert.Equal(["Car 1", "Car 2"], variant.Loads.Select(load => load.LoadId));
        Assert.Equal((double)totals.Loads[0].Energy.Total, GetEnergy(variant.Loads[0].Power), 1d);
        Assert.Equal((double)totals.Loads[1].Energy.Total, GetEnergy(variant.Loads[1].Power), 1d);
    }

    private static double GetEnergy(IEnumerable<float> powers) => powers.Sum(power => (double)power) * DayProfile.Interval.TotalHours;

    private static float GetCarPower(VariantProfile variant, double hour) => variant.Loads.Single().Power[At(hour)];

    private static int At(double hour) => (int)(hour * 12);
}
