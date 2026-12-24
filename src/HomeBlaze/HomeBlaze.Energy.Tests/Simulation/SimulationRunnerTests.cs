using HomeBlaze.Energy.Simulation;
using HomeBlaze.Energy.Simulation.Setup;
using HomeBlaze.Energy.Tests.Testing.Graph;
using HomeBlaze.History.Abstractions;
using static HomeBlaze.Energy.Tests.Testing.ResultDescription;

namespace HomeBlaze.Energy.Tests.Simulation;

/// <summary>
/// What the history has at the time of a read must not stay a gap when it comes later, and must not cause needless work when it does not change.
/// </summary>
public class SimulationRunnerTests
{
    private const int QueriesPerRead = 6;

    // Each update asks for the first recorded mode as long as there is none.
    private const int ModeQueries = 1;

    [Fact]
    public async Task WhenAStoreIsDownDuringAPiece_ThenTheNextUpdateClosesTheGap()
    {
        // Arrange: five days are 6 pieces. The store goes down within the second one, so that only the values of the charger are missing, and is
        // there again for the third one.
        await using var host = new EnergyTestHost();
        var manager = host.CreateManager(days: 5);
        host.Add(EnergyTestHost.ManagerName, manager);
        var runner = new SimulationRunner(() => [host.History]);
        host.History.BeforeQuery = (number, _) =>
        {
            host.History.IsOpen = number != ModeQueries + QueriesPerRead + 2;
            return Task.CompletedTask;
        };
        var pieces = 0;

        // Act
        var first = await UpdateAsync(host, manager, runner, _ => host.History.IsOpen |= ++pieces == 2);
        await host.AdvanceWithoutManagerAsync(TimeSpan.FromMinutes(1));
        var second = await UpdateAsync(host, manager, runner);

        // Assert
        Assert.Equal(6, pieces);
        Assert.NotEqual(Describe(await host.SimulateAsync(manager, first!.Results.To)), Describe(first.Results));
        Assert.Equal(Describe(await host.SimulateAsync(manager, second!.Results.To)), Describe(second.Results));
    }

    [Theory]
    [InlineData(QueriesPerRead + 1)] // the production
    [InlineData(QueriesPerRead + 3)] // the power of the charger
    [InlineData(2 * QueriesPerRead)] // the grid meter in the third piece
    public async Task WhenAStoreIsDownAndBackWithinAPiece_ThenTheNextUpdateClosesTheGap(int lastQueryBefore)
    {
        // Arrange: five days are 6 pieces, and one value of one of them is read while the store is down.
        await using var host = new EnergyTestHost();
        var manager = host.CreateManager(days: 5);
        host.Add(EnergyTestHost.ManagerName, manager);
        var runner = new SimulationRunner(() => [host.History]);
        host.History.BeforeQuery = (number, _) =>
        {
            if (number == ModeQueries + lastQueryBefore)
            {
                host.History.CloseForOneRead();
            }

            return Task.CompletedTask;
        };

        // Act
        var first = await UpdateAsync(host, manager, runner);
        await host.AdvanceWithoutManagerAsync(TimeSpan.FromMinutes(1));
        var second = await UpdateAsync(host, manager, runner);
        var queryCount = host.History.QueryCount;
        await host.AdvanceWithoutManagerAsync(TimeSpan.FromMinutes(1));
        await UpdateAsync(host, manager, runner);

        // Assert: the whole time is read again once.
        Assert.NotEqual(Describe(await host.SimulateAsync(manager, first!.Results.To)), Describe(first.Results));
        Assert.Equal(Describe(await host.SimulateAsync(manager, second!.Results.To)), Describe(second.Results));
        Assert.Equal(queryCount + ModeQueries + QueriesPerRead, host.History.QueryCount);
    }

    [Fact]
    public async Task WhenTwoStoresMeetWithinAStep_ThenNothingIsSimulatedAgain()
    {
        // Arrange: no store alone has the whole step, so none answers for all of it, also later.
        await using var host = new EnergyTestHost();
        var manager = host.CreateManager(days: 5);
        host.Add(EnergyTestHost.ManagerName, manager);
        var border = host.Now.AddDays(-2).AddSeconds(10);
        host.History.Limit = new HistoryCoverage(DateTimeOffset.MinValue, border);
        var other = new TestHistory(host.House.Store) { Limit = new HistoryCoverage(border, DateTimeOffset.MaxValue) };
        var runner = new SimulationRunner(() => [host.History, other]);
        await UpdateAsync(host, manager, runner);
        var queryCount = host.History.QueryCount + other.QueryCount;

        // Act
        await host.AdvanceWithoutManagerAsync(TimeSpan.FromMinutes(1));
        await UpdateAsync(host, manager, runner);

        // Assert
        Assert.Equal(queryCount + 2 * ModeQueries + QueriesPerRead, host.History.QueryCount + other.QueryCount);
    }

    [Fact]
    public async Task WhenAStoreTakesBackItsCoverageForAMoment_ThenNothingIsSimulatedAgain()
    {
        // Arrange: a store that writes in batches does this after a late sample, while the one in memory has the last hour.
        await using var host = new EnergyTestHost();
        var manager = host.CreateManager(days: 5);
        host.Add(EnergyTestHost.ManagerName, manager);
        var memory = new TestHistory(host.House.Store) { Limit = new HistoryCoverage(host.Now.AddHours(-1), DateTimeOffset.MaxValue) };
        var runner = new SimulationRunner(() => [host.History, memory]);
        await UpdateAsync(host, manager, runner);
        var queryCount = host.History.QueryCount + memory.QueryCount;

        // Act
        host.History.Limit = new HistoryCoverage(DateTimeOffset.MinValue, host.Now.AddDays(-1));
        await host.AdvanceWithoutManagerAsync(TimeSpan.FromMinutes(1));
        await UpdateAsync(host, manager, runner);
        host.History.Limit = null;
        await host.AdvanceWithoutManagerAsync(TimeSpan.FromMinutes(1));
        var update = await UpdateAsync(host, manager, runner);

        // Assert: one read per update, each from at most both stores.
        Assert.InRange(host.History.QueryCount + memory.QueryCount - queryCount, QueriesPerRead, 2 * 2 * (ModeQueries + QueriesPerRead));
        Assert.Equal(Describe(await host.SimulateAsync(manager, update!.Results.To)), Describe(update.Results));
    }

    [Fact]
    public async Task WhenValuesAreMissingWhileACarStaysPluggedIn_ThenEveryStepCountsOnce()
    {
        // Arrange: the car of the first day stays, so every piece reads from its plug in again. The grid meter is gone from 16:00 to 07:00.
        await using var host = new EnergyTestHost();
        var manager = host.CreateManager(days: 5);
        host.Add(EnergyTestHost.ManagerName, manager);
        for (var day = -5; day < 0; day++)
        {
            host.House.RecordPluggedIn("/Charger/IsPluggedIn", host.Now.AddDays(day).AddHours(19), true);
        }

        host.House.Record("/Grid/Power", host.Now.AddDays(-4).AddHours(16), null);
        var runner = new SimulationRunner(() => [host.History]);

        // Act
        await UpdateAsync(host, manager, runner);
        for (var minute = 0; minute < 4; minute++)
        {
            await host.AdvanceWithoutManagerAsync(TimeSpan.FromMinutes(1));
            await UpdateAsync(host, manager, runner);
        }

        // Assert: the last update reaches 30 s beyond the five days.
        var (path, share) = Assert.Single(runner.GetMissingShares());
        Assert.Equal(("/Grid/Power", 15m * 120m / (5m * 24m * 120m + 1m)), (path, share));
    }

    private static Task<SimulationUpdate?> UpdateAsync(
        EnergyTestHost host, EnergyManager manager, SimulationRunner runner, Action<decimal>? reportProgress = null) => runner.UpdateAsync(
            host.CreateSetup(manager), host.Now, reportProgress ?? (_ => { }), isOutdated: () => false, CancellationToken.None);
}
