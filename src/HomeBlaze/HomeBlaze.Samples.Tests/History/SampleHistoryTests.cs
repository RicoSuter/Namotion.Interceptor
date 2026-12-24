using HomeBlaze.Abstractions;
using HomeBlaze.History;
using HomeBlaze.History.Abstractions;
using HomeBlaze.Samples.History;
using HomeBlaze.Samples.Tests.Testing;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;

namespace HomeBlaze.Samples.Tests.History;

public class SampleHistoryTests
{
    [Fact]
    public async Task WhenThereIsNoHistory_ThenTheHouseCreatesTheLastTwoWeeks()
    {
        // Arrange
        await using var host = new HouseTestHost();
        var house = host.CreateHouse();
        house.IsSampleHistoryEnabled = true;

        // Act
        await host.StartHouseAsync(house);

        // Assert
        var until = host.History.CoverageRanges[0].From;
        Assert.Equal((until.Date.AddDays(-14), until), (house.SampleHistory!.From.UtcDateTime, house.SampleHistory.Until));
        var powers = await Task.WhenAll(
            QueryAsync(host, "/House/GridMeter/MeasuredPower"),
            QueryAsync(host, "/House/HouseholdMeter/MeasuredPower"),
            QueryAsync(host, "/House/ProductionMeter/MeasuredPower"),
            QueryAsync(host, "/House/Battery/Power"),
            QueryAsync(host, "/House/Chargers[Day]/ChargingPower"));
        Assert.All(powers, series => Assert.Equal(14 * 24 * 4, series.Length));
        for (var index = 0; index < powers[0].Length; index++)
        {
            Assert.Equal(powers[1][index] + powers[4][index] - powers[2][index] - powers[3][index], powers[0][index]);
        }
    }

    [Fact]
    public async Task WhenTheSampleHistoryIsCreated_ThenItHasEveryRecordedValueOfTheDevices()
    {
        // Arrange
        await using var host = new HouseTestHost();
        var house = await host.StartHouseAsync();
        Assert.Null(house.SampleHistory);

        // Act
        await house.CreateSampleHistoryAsync(CancellationToken.None);

        // Assert
        var sampleHistory = house.SampleHistory!;
        IInterceptorSubject[] devices = [house.GridMeter, house.ProductionMeter, house.HouseholdMeter, house.Battery, .. house.Chargers.Values, .. house.Chargers.Values.Select(charger => charger.Car)];
        var properties = devices.SelectMany(device => device.TryGetRegisteredSubject()!.Properties).Where(property => property.HasHistory()).ToArray();
        Assert.True(properties.Length >= 20);
        foreach (var property in properties)
        {
            var path = property.GetHistoryPath(host.Resolver)!;
            var sample = await sampleHistory.GetSampleAtOrBeforeAsync(path, sampleHistory.Until.AddTicks(-1), CancellationToken.None);
            Assert.True(sample is not null, $"No sample of {path}.");

            // The time of the last minute is the present one, so the devices still have its values.
            Assert.Equal(property.GetValue() is null, sample is { Number: null, Json: null });
        }
    }

    [Fact]
    public async Task WhenAnotherPathIsRead_ThenTheSampleHistoryHasNoValues()
    {
        // Arrange
        await using var host = new HouseTestHost();
        var house = await host.StartHouseAsync();
        await house.CreateSampleHistoryAsync(CancellationToken.None);
        var query = new HistoryQuery("/Other/GridMeter/MeasuredPower", house.SampleHistory!.From, house.SampleHistory.Until);

        // Act
        var series = await house.SampleHistory.QueryAsync(query, CancellationToken.None);

        // Assert
        Assert.Equal((query.PropertyPath, 0), (series.PropertyPath, series.Points.Length));
        Assert.Null(await house.SampleHistory.GetSampleAtOrBeforeAsync("/House/Name", house.SampleHistory.Until.AddTicks(-1), CancellationToken.None));
    }

    [Fact]
    public async Task WhenTheHouseIsRenamed_ThenItsSampleHistoryFollows()
    {
        // Arrange
        await using var host = new HouseTestHost();
        var house = await host.StartHouseAsync();
        await house.CreateSampleHistoryAsync(CancellationToken.None);

        // Act
        host.Root.Children = new Dictionary<string, IInterceptorSubject> { ["History"] = host.History, ["Home"] = house };

        // Assert
        Assert.NotEmpty(await QueryAsync(host, "/Home/GridMeter/MeasuredPower"));
        Assert.DoesNotContain(await QueryAsync(host, "/House/GridMeter/MeasuredPower"), value => value is not null);
    }

    [Fact]
    public async Task WhenHistoryHasRecordedTheLastMonth_ThenThereIsNoRoomForSamples()
    {
        // Arrange
        await using var host = new HouseTestHost();
        host.History.CoverageRanges = [new HistoryCoverage(host.Now.AddDays(-60), host.Now)];
        var house = host.CreateHouse();
        house.IsSampleHistoryEnabled = true;

        // Act
        await host.StartHouseAsync(house);

        // Assert
        Assert.Null(house.SampleHistory);
        Assert.Equal(ServiceStatus.Running, house.Status);
        Assert.Contains("already recorded", house.StatusMessage);
        await Assert.ThrowsAsync<InvalidOperationException>(() => house.CreateSampleHistoryAsync(CancellationToken.None));
    }

    [Fact]
    public async Task WhenTheHouseHasASampleHistory_ThenItsCountersBeginAgainAt0()
    {
        // Arrange
        await using var host = new HouseTestHost();
        var house = host.CreateHouse();
        house.IsSampleHistoryEnabled = true;

        // Act
        await host.StartHouseAsync(house);

        // Assert: what it has lived before its start would look like energy in the history.
        var samples = house.SampleHistory!;
        var first = await samples.GetSampleAtOrBeforeAsync("/House/HouseholdMeter/TotalImportedEnergy", samples.From, CancellationToken.None);
        Assert.Equal(0d, first!.Number);
        Assert.Equal((0m, 0m), (house.HouseholdMeter.TotalImportedEnergy, house.Chargers[HouseTestHost.DayCar].TotalConsumedEnergy));
    }

    [Fact]
    public async Task WhenAnotherHouseHasASampleHistory_ThenThereIsNoSecondOne()
    {
        // Arrange
        await using var host = new HouseTestHost();
        var first = await host.StartHouseAsync();
        var second = await host.StartHouseAsync(name: "Second");
        await first.CreateSampleHistoryAsync(CancellationToken.None);

        // Act
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => second.CreateSampleHistoryAsync(CancellationToken.None));

        // Assert
        Assert.Contains("another simulated house", exception.Message);
    }

    private static async Task<double?[]> QueryAsync(HouseTestHost host, string path)
    {
        var until = new DateTimeOffset(host.Now.Date, TimeSpan.Zero);
        var query = new HistoryQuery(
            path, until.AddDays(-14), until, TimeSpan.FromMinutes(15), HistoryAggregations.Last);
        var series = await host.Context.GetService<Namotion.Interceptor.Registry.Abstractions.ISubjectRegistry>().QueryHistoryAsync(query, CancellationToken.None);
        return [.. series.Points.Select(point => point.Number)];
    }
}
