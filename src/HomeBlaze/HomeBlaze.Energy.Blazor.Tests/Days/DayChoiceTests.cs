using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Blazor.Days;
using HomeBlaze.Energy.Blazor.Tests.Testing;
using HomeBlaze.Energy.Results;
using HomeBlaze.Energy.Results.Profiles;
using static HomeBlaze.Energy.Blazor.Tests.Testing.TimelineDay;

namespace HomeBlaze.Energy.Blazor.Tests.Days;

/// <summary>The day that the page shows. The results have three days: the day before <see cref="TimelineDay.Date"/>, this day and today until 14:00.</summary>
public class DayChoiceTests
{
    private const int Today = 2;

    [Fact]
    public void WhenTheCarOfTodayStillWaitsWithTheEnergyManager_ThenTheLastFinishedDayIsShown()
    {
        // Arrange: really it is full since 09:00.
        var results = Create(
            [Charging(8, 9, 11000m), Charging(32, 33, 11000m)],
            [Charging(10, 12, 5500m, reason: LoadReasonKind.OnSurplus), Idle(32, 38, LoadReasonKind.WaitingForSurplus)],
            [Session(8, 18, (8, 9), (10, 12)), Session(32, null, (32, 33), null, missingEnergy: 11000m)]);

        // Act & Assert
        Assert.Equal(1, DayChoice.Find(results, day: null));
    }

    [Fact]
    public void WhenBothSidesOfTodayHaveFinished_ThenTodayIsShown()
    {
        // Arrange
        var results = Create(
            [Charging(32, 33, 11000m)], [Charging(34, 36, 5500m, reason: LoadReasonKind.OnSurplus)], [Session(32, null, (32, 33), (34, 36))]);

        // Act & Assert
        Assert.Equal(Today, DayChoice.Find(results, day: null));
    }

    [Fact]
    public void WhenNoCarWasThereToday_ThenTheLastDayWithAChargeIsShown()
    {
        // Arrange
        var results = Create([Charging(8, 9, 11000m)], [], [Session(8, 18, (8, 9), null)]);

        // Act & Assert
        Assert.Equal(1, DayChoice.Find(results, day: null));
    }

    [Fact]
    public void WhenNoCarEverCharged_ThenTodayIsShown() => Assert.Equal(Today, DayChoice.Find(Create([], [], []), day: null));

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(2, Today)]
    [InlineData(-40, 1)]
    [InlineData(40, 1)]
    public void WhenADayIsChosen_ThenItIsShownUnlessThereIsNone(int offset, int expected)
    {
        // Arrange
        var results = Create([Charging(8, 9, 11000m)], [], [Session(8, 18, (8, 9), null)]);

        // Act & Assert: the usual one otherwise.
        Assert.Equal(expected, DayChoice.Find(results, Date.AddDays(offset - 1)));
    }
}
