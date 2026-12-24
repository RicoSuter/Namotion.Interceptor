using HomeBlaze.History;
using HomeBlaze.History.Abstractions;
using HomeBlaze.History.InMemory;
using HomeBlaze.Samples.Tests.Testing;
using Namotion.Interceptor;

namespace HomeBlaze.Samples.Tests.History;

public class SampleHistoryPathTests
{
    private const string DevicePath = "/Device/Power";
    private static readonly DateTimeOffset RecordingStart = new(2026, 4, 9, 15, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(HistoryCalendarUnit.Day)]
    [InlineData(HistoryCalendarUnit.Week)]
    [InlineData(HistoryCalendarUnit.Month)]
    public async Task WhenAHouseHasASampleHistory_ThenAnotherDeviceHasTheSameValuesAsWithoutIt(HistoryCalendarUnit unit)
    {
        // Arrange: a device with at first 1000 W, whose first day, week and month the samples cover longer than the recording.
        await using var host = new HouseTestHost();
        var recorded = RecordDevice(host.Now);
        var sampleHistory = await CreateSampleHistoryAsync(host);
        foreach (var aggregation in HistoryAggregations.All)
        {
            var query = new HistoryQuery(
                DevicePath, RecordingStart.AddDays(-1), host.Now, HistoryBucket.Calendar(unit, TimeZoneInfo.Utc), aggregation);
            var expected = await new IHistoryStore[] { recorded }.QueryHistoryAsync(query, CancellationToken.None);

            // Act
            var series = await new IHistoryStore[] { recorded, sampleHistory }.QueryHistoryAsync(query, CancellationToken.None);

            // Assert
            Assert.Contains(expected.Points, point => point.Number is not null);
            Assert.Equal(expected.Points.AsEnumerable(), series.Points);
            Assert.Equal(expected.CoverageRanges.AsEnumerable(), series.CoverageRanges);
        }
    }

    [Fact]
    public async Task WhenAHouseHasASampleHistory_ThenTheFirstDayOfAnotherDeviceHasItsEnergy()
    {
        // Arrange
        await using var host = new HouseTestHost();
        IHistoryStore[] stores = [RecordDevice(host.Now), await CreateSampleHistoryAsync(host)];
        var query = new HistoryQuery(
            DevicePath, RecordingStart.AddHours(-15), RecordingStart.AddHours(9), HistoryBucket.Calendar(HistoryCalendarUnit.Day, TimeZoneInfo.Utc),
            HistoryAggregations.Integral);

        // Act
        var series = await stores.QueryHistoryAsync(query, CancellationToken.None);

        // Assert: 9 hours from 15:00 on.
        Assert.Equal(9000d, series.Points.Single().Number!.Value, 3);
    }

    [Fact]
    public async Task WhenAHouseHasASampleHistory_ThenItOnlyAnswersForTheSampledValues()
    {
        // Arrange
        await using var host = new HouseTestHost();
        var sampleHistory = await CreateSampleHistoryAsync(host);

        // Act
        host.Root.Children = new Dictionary<string, IInterceptorSubject>(host.Root.Children.Where(child => child.Key != "House"))
        {
            ["Home"] = host.Root.Children["House"]
        };

        // Assert: it follows the renamed house, whose own values have no samples.
        Assert.True(sampleHistory.AnswersFor("/Home/GridMeter/MeasuredPower"));
        Assert.True(sampleHistory.AnswersFor("/Home/Chargers[Day]/IsPluggedIn"));
        Assert.False(sampleHistory.AnswersFor("/House/GridMeter/MeasuredPower"));
        Assert.False(sampleHistory.AnswersFor("/Home/IsCloudy"));
        Assert.False(sampleHistory.AnswersFor("/Home/Chargers[Other]/IsPluggedIn"));
        Assert.False(sampleHistory.AnswersFor("/HomeOffice/GridMeter/MeasuredPower"));
        Assert.False(sampleHistory.AnswersFor("/Home"));
    }

    private static async Task<IHistoryStore> CreateSampleHistoryAsync(HouseTestHost host)
    {
        host.History.CoverageRanges = [new HistoryCoverage(RecordingStart, host.Now)];
        var house = await host.StartHouseAsync();
        await house.CreateSampleHistoryAsync(CancellationToken.None);
        Assert.Equal(RecordingStart, house.SampleHistory!.Until);
        return house.SampleHistory;
    }

    private static InMemoryHistoryStore RecordDevice(DateTimeOffset now)
    {
        var clock = RecordingStart;
        var store = new InMemoryHistoryStore(50, 100, TimeSpan.FromDays(30), 8192, () => clock);
        store.Record(DevicePath, RecordingStart, 1000m, typeof(decimal));
        store.Record(DevicePath, RecordingStart.AddHours(1), 1000m, typeof(decimal));
        store.Record(DevicePath, RecordingStart.AddDays(3), 2000m, typeof(decimal));
        clock = now;
        return store;
    }
}
