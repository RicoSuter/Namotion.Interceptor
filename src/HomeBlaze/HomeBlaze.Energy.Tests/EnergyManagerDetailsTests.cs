using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Tests.Testing.Graph;
using HomeBlaze.Services;
using Namotion.Interceptor.Registry;
using static HomeBlaze.Energy.Tests.Testing.ResultDescription;

namespace HomeBlaze.Energy.Tests;

/// <summary>
/// The details of the results that only the page shows.
/// </summary>
public class EnergyManagerDetailsTests
{
    [Fact]
    public async Task WhenTheSimulationRunsInPieces_ThenTheLastDaysAndTheirPeriodsAreThoseOfOneRun()
    {
        // Arrange: 35 days in pieces of 23 hours, so every piece drops a day at another time.
        await using var host = new EnergyTestHost(recordedDays: 36);

        // Act
        var manager = await host.StartAsync(host.CreateManager(days: 35));
        await host.AdvanceAsync(TimeSpan.FromHours(11));

        // Assert: the day that has just started is the last one.
        var results = manager.Comparison!;
        Assert.Equal(Describe(await host.SimulateAsync(manager, results.To)), Describe(results));
        Assert.Equal(
            Enumerable.Range(-30, 31).Select(day => DateOnly.FromDateTime(host.Now.UtcDateTime.AddDays(day))),
            results.DayProfiles.Select(profile => profile.Date));
        Assert.All(results.DayProfiles.SkipLast(1), profile => Assert.Contains(
            profile.WithManager.Loads.Single().Periods, period => period is { Reason: LoadReasonKind.OnSurplus, MaximumPower: 6900m }));
    }

    [Fact]
    public async Task WhenResultsArePublished_ThenTheirDetailsAreNeitherRecordedNorSaved()
    {
        // Arrange
        await using var host = new EnergyTestHost();

        // Act
        var manager = await host.StartAsync();

        // Assert
        Assert.NotEmpty(manager.Comparison!.DayProfiles);
        Assert.NotEmpty(manager.Comparison.DayProfiles[0].WithManager.Loads.Single().Periods);
        Assert.Null(manager.TryGetRegisteredSubject()!.TryGetProperty(nameof(EnergyManager.Comparison))!.GetStateMetadata());
        Assert.DoesNotContain(nameof(EnergyManager.Comparison), host.CreateSerializer().Serialize(manager), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task WhenNothingWasRecordedAtFirst_ThenTheStartOfTheCoveredTimeIsKnown()
    {
        // Arrange: the grid meter was added on the second of the two days.
        await using var host = new EnergyTestHost();
        var manager = host.CreateManager();
        host.Add("Late", new TestMeter());
        host.House.Record("/Late/Power", host.Now.AddDays(-1), 500m);
        manager.Site.GridMeters[0].Path = "/Late/Power";

        // Act
        await host.StartAsync(manager);

        // Assert
        Assert.Equal(host.Now.AddDays(-2), manager.Comparison!.From);
        Assert.Equal(host.Now.AddDays(-1), manager.Comparison.CoveredFrom);
    }
}
