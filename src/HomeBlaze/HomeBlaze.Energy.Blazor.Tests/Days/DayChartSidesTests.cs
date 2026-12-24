using HomeBlaze.Energy.Blazor.Days;
using HomeBlaze.Energy.Blazor.Tests.Testing;
using HomeBlaze.Energy.Blazor.Timelines;
using HomeBlaze.Energy.Results.Profiles;
using HomeBlaze.Energy.Results.RealManager;

namespace HomeBlaze.Energy.Blazor.Tests.Days;

public class DayChartSidesTests
{
    private static readonly DateOnly Day = new(2026, 5, 19);

    [Fact]
    public void WhenTheManagerIsSwitchedOnDuringTheDay_ThenEachSideGoesOnWithTheOtherHouseAfterAGap()
    {
        // Arrange: really at 08:00, without the manager at 09:00 and with it at 11:00.
        var profile = TestResults.Profile(Day);

        // Act
        var sides = new DayChartSides(profile, CreateActiveTime(profile, fromHour: 9));

        // Assert
        var (_, withoutManager, withManager) = sides.Loads.Single();
        Assert.Equal((false, "Without the energy manager"), (sides.IsRealWithoutManager, sides.Title));
        Assert.Equal((4140f, float.NaN, 4140f, 0f), (withoutManager[8 * 12 + 1], withoutManager[9 * 12], withoutManager[9 * 12 + 1], withoutManager[11 * 12 + 1]));
        Assert.Equal((0f, float.NaN, 0f, 0f), (withManager[8 * 12 + 1], withManager[9 * 12], withManager[9 * 12 + 1], withManager[11 * 12 + 1]));
        Assert.Equal(float.NaN, sides.BatteryWithManager[9 * 12]);
    }

    [Fact]
    public void WhenTheManagerControlledNothing_ThenTheRealValuesAreThoseWithoutIt()
    {
        // Arrange
        var profile = TestResults.Profile(Day);

        // Act
        var sides = new DayChartSides(profile, ActiveTime.Create(TestResults.Create()));

        // Assert
        Assert.Equal((true, "What really happened"), (sides.IsRealWithoutManager, sides.Title));
        Assert.Equal(profile.Real.Loads[0].Power.ToArray(), sides.Loads[0].WithoutManager.ToArray());
        Assert.Equal(profile.WithManager.Loads[0].Power.ToArray(), sides.Loads[0].WithManager.ToArray());
    }

    private static ActiveTime CreateActiveTime(DayProfile profile, int fromHour)
    {
        var results = TestResults.Create();
        return ActiveTime.Create(results with { ActivePeriods = [new ActivePeriod(profile.Start.AddHours(fromHour), results.To)], DayProfiles = [profile] });
    }
}
