using HomeBlaze.History.Abstractions;
using HomeBlaze.Samples.History;

namespace HomeBlaze.Samples.Tests.History;

public class SampleHistoryPeriodTests
{
    private static readonly DateTimeOffset Today = new(2026, 4, 13, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Now = Today.AddHours(12);

    [Fact]
    public void WhenNothingIsRecorded_ThenItIsTheLast14DaysAndToday()
    {
        // Act & Assert
        Assert.Equal(new SampleHistoryPeriod(Today.AddDays(-14), Now), Find());
    }

    [Fact]
    public void WhenRecordingBeganInTheLastDays_ThenItEndsThere()
    {
        // Arrange: recorded twice, with a pause that stays one.
        var first = new HistoryCoverage(Now.AddDays(-3), Now.AddDays(-2));
        var second = new HistoryCoverage(Now.AddMinutes(-1), Now);

        // Act & Assert
        Assert.Equal(new SampleHistoryPeriod(Today.AddDays(-17), Now.AddDays(-3)), Find(second, first));
    }

    [Fact]
    public void WhenTheLastMonthIsRecorded_ThenThereIsNone()
    {
        // Act & Assert
        Assert.Null(Find(new HistoryCoverage(Now.AddDays(-400), Now)));
    }

    [Fact]
    public void WhenAnOlderRecordingEndedLongAgo_ThenItDoesNotCount()
    {
        // Act & Assert
        Assert.Equal(
            new SampleHistoryPeriod(Today.AddDays(-14), Now.AddSeconds(-1)),
            Find(new HistoryCoverage(Now.AddDays(-80), Now.AddDays(-60)), new HistoryCoverage(Now.AddSeconds(-1), Now)));
    }

    [Fact]
    public void WhenAnOlderRecordingReachesIntoThePeriod_ThenItBeginsADayLater()
    {
        // Arrange: so that no value of before the gap seems to hold through it.
        var older = new HistoryCoverage(Now.AddDays(-80), Now.AddDays(-35));
        var newer = new HistoryCoverage(Now.AddDays(-25), Now);

        // Act & Assert
        Assert.Equal(new SampleHistoryPeriod(Today.AddDays(-34), Now.AddDays(-25)), Find(older, newer));
    }

    private static SampleHistoryPeriod? Find(params HistoryCoverage[] ranges) => SampleHistoryPeriod.Find(ranges, Now, TimeZoneInfo.Utc);
}
