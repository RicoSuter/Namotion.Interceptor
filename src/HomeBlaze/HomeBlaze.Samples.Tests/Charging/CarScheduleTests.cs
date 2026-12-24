using HomeBlaze.Samples.Charging;

namespace HomeBlaze.Samples.Tests.Charging;

public class CarScheduleTests
{
    private static readonly DateTime Monday = new(2026, 4, 13, 0, 0, 0, DateTimeKind.Unspecified);

    [Theory]
    [InlineData(8, 59, false)]
    [InlineData(9, 0, true)]
    [InlineData(16, 59, true)]
    [InlineData(17, 0, false)]
    public void WhenTheCarIsHomeDuringTheDay_ThenItIsHomeFromArrivalToDeparture(int hour, int minute, bool isHome)
    {
        // Arrange
        var schedule = new CarSchedule(new TimeOnly(9, 0), new TimeOnly(17, 0), 0);

        // Act & Assert
        Assert.Equal(isHome, schedule.IsHome(Monday.AddHours(hour).AddMinutes(minute)));
    }

    [Theory]
    [InlineData(6, 59, true)]
    [InlineData(7, 0, false)]
    [InlineData(18, 29, false)]
    [InlineData(18, 30, true)]
    [InlineData(23, 59, true)]
    public void WhenTheCarIsHomeInTheEvening_ThenItStaysOverMidnight(int hour, int minute, bool isHome)
    {
        // Arrange
        var schedule = new CarSchedule(new TimeOnly(18, 30), new TimeOnly(7, 0), 0);

        // Act & Assert
        Assert.Equal(isHome, schedule.IsHome(Monday.AddHours(hour).AddMinutes(minute)));
    }

    [Fact]
    public void WhenTheCarLeavesEarlyEveryTwoWeeks_ThenItDoesOnExactlyOneOfAny14Days()
    {
        // Arrange
        var schedule = new CarSchedule(new TimeOnly(9, 0), new TimeOnly(17, 0), 14);

        for (var first = 0; first < 14; first++)
        {
            // Act
            var earlyDays = Enumerable.Range(first, 14)
                .Select(day => Monday.AddDays(day))
                .Where(day => schedule.IsHome(day.AddHours(12)) && !schedule.IsHome(day.AddHours(13)))
                .ToArray();

            // Assert
            Assert.Single(earlyDays);
        }
    }
}
