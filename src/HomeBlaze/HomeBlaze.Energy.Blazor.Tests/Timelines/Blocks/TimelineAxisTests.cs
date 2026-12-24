using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Blazor.Tests.Testing;
using HomeBlaze.Energy.Blazor.Timelines;
using HomeBlaze.Energy.Blazor.Timelines.Blocks;
using HomeBlaze.Energy.Blazor.Timelines.Stretches;
using HomeBlaze.Energy.Results;
using HomeBlaze.Energy.Results.Profiles;
using static HomeBlaze.Energy.Blazor.Tests.Testing.TimelineDay;

namespace HomeBlaze.Energy.Blazor.Tests.Timelines.Blocks;

public class TimelineAxisTests
{
    [Fact]
    public void WhenTheCarWasThereOnlyDuringTheDay_ThenTheAxisBeginsBeforeAndEndsAfterIt()
    {
        // Arrange
        var results = Create([Charging(8.25, 10, 11000m), Idle(10, 17.5)], [], [Session(8.25, 17.5, (8.25, 10), null)]);

        // Act & Assert
        Assert.Equal((7d, 18d), GetRange(results));
    }

    [Fact]
    public void WhenLittleHappened_ThenTheAxisHasAtLeastSixHours()
    {
        // Arrange
        var results = Create([Charging(12, 13, 11000m)], [], [Session(12, 13, (12, 13), null)]);

        // Act
        var (from, to) = GetRange(results);

        // Assert
        Assert.True(from <= 11 && to >= 14);
        Assert.Equal(6d, to - from);
    }

    [Fact]
    public void WhenACarStandsThereForDays_ThenOnlyWhatChangesDecidesWhatTheAxisShows()
    {
        // Arrange
        var results = Create([Idle(-5, 0), Idle(0, 24), Idle(24, 30)], [Charging(13, 14, 4000m)], [Session(-5, 30, null, (13, 14), missingEnergy: 2000m)]);

        // Act
        var (from, to) = GetRange(results);

        // Assert
        Assert.True(from <= 12 && to >= 15);
        Assert.Equal(6d, to - from);
    }

    [Fact]
    public void WhenNothingChangesOnTheWholeDay_ThenTheAxisShowsNoon()
    {
        // Arrange
        var results = Create([Idle(-5, 0), Idle(0, 24), Idle(24, 30)], [], [Session(-5, 30, null, null, missingEnergy: 2000m)]);

        // Act & Assert
        Assert.Equal((9d, 15d), GetRange(results));
    }

    [Fact]
    public void WhenTheDayHasJustBegun_ThenTheAxisShowsWhatThereIsOfIt()
    {
        // Arrange: it is 01:30, and the car is full since yesterday.
        var results = Create([Charging(-3, -2, 11000m), Idle(-2, 0), Idle(0, 1.5)], [], [Session(-3, null, (-3, -2), null)], to: 1.5);

        // Act & Assert
        Assert.Equal((0d, 6d), GetRange(results));
    }

    [Fact]
    public void WhenTheSimulationBeginsWithACar_ThenThisIsNoChange()
    {
        // Arrange: it stands there from midnight, when the simulation begins, until 18:00.
        var results = Create([Idle(0, 18)], [], [Session(0, 18, null, null)]) with { From = At(0) };

        // Act & Assert
        Assert.Equal((15d, 21d), GetRange(results));
    }

    [Fact]
    public void WhenACarStillWaits_ThenTheAxisReachesThePresent()
    {
        // Arrange
        var results = Create([], [Idle(8, 20, LoadReasonKind.WaitingForSurplus)], [Session(8, null, null, null, missingEnergy: 9000m)], to: 20);

        // Act & Assert
        Assert.Equal((7d, 21d), GetRange(results));
    }

    [Fact]
    public void WhenACarOnlyStandsThereBeforeALongGap_ThenTheAxisShowsTheRecordedTime()
    {
        // Arrange: nothing was recorded from 06:00 on.
        var results = Create([Idle(-5, 0), Idle(0, 6)], [], [Session(-5, 40, null, null, missingEnergy: 2000m)]);

        // Act & Assert
        Assert.Equal((0d, 6d), GetRange(results));
    }

    [Fact]
    public void WhenACarChargesOverMidnight_ThenTheAxisReachesTheEndOfTheDayAndNotFurther()
    {
        // Arrange
        var results = Create([Idle(21, 22), Charging(22, 24, 11000m), Charging(24, 25, 11000m)], [], [Session(21, 25, (22, 25), null)]);

        // Act & Assert
        Assert.Equal((18d, 24d), GetRange(results));
    }

    [Theory]
    [InlineData(2026, 10, 25, 25)]
    [InlineData(2026, 3, 29, 23)]
    public void WhenTheClockChanges_ThenTheAxisHasEveryHourOfTheDayOnce(int year, int month, int day, int hours)
    {
        // Arrange: a car that charges from midnight to midnight.
        var timeZone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Zurich");
        var midnight = new DateTime(year, month, day, 0, 0, 0, DateTimeKind.Unspecified);
        var start = new DateTimeOffset(midnight, timeZone.GetUtcOffset(midnight)).ToUniversalTime();
        var charging = Charging(0, 1, 11000m) with { From = start, To = start.AddHours(hours) };
        var profile = TestResults.Profile(new DateOnly(year, month, day), intervals: hours * 12) with { Start = start };
        profile = profile with { Real = profile.Real with { Loads = [new LoadProfile("Left", [], [charging])] } };
        var results = TestResults.Create(to: start.AddDays(2)) with { DayProfiles = [profile] };

        // Act
        var axis = TimelineAxis.Create(DayTimelineBuilder.Create(results, 0, []), profile.Date, timeZone);

        // Assert
        Assert.Equal((start, start.AddHours(hours)), (axis.From, axis.To));
        Assert.Equal(hours * TimelineAxis.HourHeight, axis.Height);
        Assert.Equal(hours + 1, axis.Hours.Count());
    }

    private static (double From, double To) GetRange(SimulationComparison results)
    {
        var axis = TimelineAxis.Create(DayTimelineBuilder.Create(results, 1, []), Date, TimeZoneInfo.Utc);
        return ((axis.From - At(0)).TotalHours, (axis.To - At(0)).TotalHours);
    }
}
