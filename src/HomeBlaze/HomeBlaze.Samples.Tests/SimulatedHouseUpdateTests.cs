using HomeBlaze.Abstractions;
using HomeBlaze.History.Abstractions;
using HomeBlaze.Samples.Tests.Testing;

namespace HomeBlaze.Samples.Tests;

/// <summary>How the service of a house starts, and what happens when something goes wrong in an update.</summary>
public class SimulatedHouseUpdateTests
{
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    [Fact]
    public async Task WhenTheChargersChangeDuringAnUpdate_ThenTheNextUpdateShowsTheNewOnes()
    {
        // Arrange
        await using var host = new HouseTestHost();
        var house = await host.StartHouseAsync();
        var added = new SimulatedCharger { ArrivalTime = new TimeOnly(10, 0), DepartureTime = new TimeOnly(16, 0) };
        host.Time.RunOnNextTimeZoneRead(() => house.Chargers = new Dictionary<string, SimulatedCharger> { ["Added"] = added });

        // Act
        await host.AdvanceAsync(Minute);
        var during = (house.Status, house.StatusMessage);
        await host.AdvanceAsync(Minute);

        // Assert
        Assert.Equal((ServiceStatus.Running, null), during);
        Assert.Equal((ServiceStatus.Running, null), (house.Status, house.StatusMessage));
        Assert.True(added.IsPluggedIn);
    }

    [Fact]
    public async Task WhenOnlySomeUpdatesSucceed_ThenTheHouseKnowsItsLastOne()
    {
        // Arrange: an idle battery keeps its values for hours, so their age says nothing about the house.
        await using var host = new HouseTestHost();
        var house = await host.StartHouseAsync();

        // Act
        await host.AdvanceAsync(Minute);
        var updated = house.LastUpdated;
        host.Time.RunOnNextTimeZoneRead(() => throw new InvalidOperationException("Broken clock."));
        await host.AdvanceAsync(Minute);

        // Assert
        Assert.Equal(host.Now - Minute, updated);
        Assert.Equal(updated, house.LastUpdated);
    }

    [Fact]
    public async Task WhenAnUpdateFailsUnexpectedly_ThenItIsLoggedAndTheHouseGoesOn()
    {
        // Arrange
        await using var host = new HouseTestHost();
        var house = await host.StartHouseAsync();
        host.Time.RunOnNextTimeZoneRead(() => throw new InvalidOperationException("Broken clock."));

        // Act
        await host.AdvanceAsync(Minute);
        var failed = (house.Status, house.StatusMessage);
        await host.AdvanceAsync(Minute);

        // Assert
        Assert.Equal((ServiceStatus.Error, "Broken clock."), failed);
        Assert.Equal((ServiceStatus.Running, null), (house.Status, house.StatusMessage));
        Assert.Equal(host.Now, house.HouseTime);
        Assert.Contains("Broken clock.", Assert.Single(host.Logger.Errors).Message);
    }

    [Fact]
    public async Task WhenAStoreIsStillOpening_ThenThereIsNoSampleHistory()
    {
        // Arrange
        await using var host = new HouseTestHost();
        var coverage = host.History.CoverageRanges;
        host.History.CoverageRanges = [];
        var house = host.CreateHouse();
        house.IsSampleHistoryEnabled = true;
        await host.StartHouseAsync(house);

        // Act: longer than the house waits.
        await host.AdvanceAsync(TimeSpan.FromSeconds(30));

        // Assert
        Assert.Equal((ServiceStatus.Running, null), (house.Status, house.SampleHistory));
        Assert.Contains("not opened", house.StatusMessage);
        await Assert.ThrowsAsync<InvalidOperationException>(() => house.CreateSampleHistoryAsync(CancellationToken.None));

        // Act
        host.History.CoverageRanges = coverage;
        await house.CreateSampleHistoryAsync(CancellationToken.None);

        // Assert
        Assert.Equal(coverage[0].From, house.SampleHistory?.Until);
        Assert.Null(house.StatusMessage);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task WhenAStoreIsDisabledOrCouldNotOpen_ThenTheHouseDoesNotWaitForIt(bool isEnabled, bool hasFailed)
    {
        // Arrange
        await using var host = new HouseTestHost();
        host.Add("Closed", new TestHistory { IsEnabled = isEnabled, HasFailed = hasFailed });
        var house = host.CreateHouse();
        house.IsSampleHistoryEnabled = true;

        // Act
        await host.StartHouseAsync(house);

        // Assert
        Assert.Equal((ServiceStatus.Running, null), (house.Status, house.StatusMessage));
        Assert.NotNull(house.SampleHistory);
    }
}
