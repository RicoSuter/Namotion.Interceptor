using Microsoft.Extensions.Time.Testing;
using Namotion.Devices.Wallbox.Tests.Testing;
using Xunit;

namespace Namotion.Devices.Wallbox.Tests.Energy;

public class WallboxChargerEnergyTests
{
    [Theory]
    [InlineData(194, true)]  // Charging
    [InlineData(0, true)]    // Offline: whether a vehicle is plugged in is unknown
    [InlineData(161, false)] // Ready, without a vehicle
    public async Task WhenTwoPollsAfterNewYearShowTheStatus_ThenTheFormerYearIsReadAgainUnlessNoSessionRuns(int statusId, bool isReadAgain)
    {
        // Arrange
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2027, 1, 1, 0, 5, 0, TimeSpan.Zero));
        var (charger, handler) = TestCharger.Create(
            () => Task.FromResult("{\"status_id\":" + statusId + ",\"config_data\":{\"group_id\":1,\"charger_id\":2}}"),
            () => Task.FromResult("{}"));
        charger.SetSessionsTimeProvider(timeProvider);
        await charger.PollAsync(CancellationToken.None);
        timeProvider.Advance(TimeSpan.FromMinutes(31));
        await charger.PollAsync(CancellationToken.None);
        var sessionReadsAfterTheSecondPoll = CountSessionReads(handler);

        // Act
        timeProvider.Advance(TimeSpan.FromMinutes(31));
        await charger.PollAsync(CancellationToken.None);

        // Assert: the current year is read again, and the former one with it while it is not complete.
        Assert.Equal(isReadAgain ? 2 : 1, CountSessionReads(handler) - sessionReadsAfterTheSecondPoll);
    }

    [Fact]
    public void WhenSessionsWereNotRead_ThenTotalConsumedEnergyIsNull()
    {
        // Act
        var value = WallboxCharger.GetTotalConsumedEnergy(currentValue: null, sessionsEnergy: null, currentSessionEnergy: 5000m);

        // Assert
        Assert.Null(value);
    }

    [Fact]
    public void WhenCharging_ThenCurrentSessionIsAdded()
    {
        // Act
        var value = WallboxCharger.GetTotalConsumedEnergy(currentValue: 100000m, sessionsEnergy: 100000m, currentSessionEnergy: 5000m);

        // Assert
        Assert.Equal(105000m, value);
    }

    [Fact]
    public void WhenUnpluggedBeforeSessionsRefresh_ThenValueDoesNotDecrease()
    {
        // Act
        var value = WallboxCharger.GetTotalConsumedEnergy(currentValue: 105000m, sessionsEnergy: 100000m, currentSessionEnergy: 0m);

        // Assert
        Assert.Equal(105000m, value);
    }

    [Fact]
    public void WhenSessionsRefreshIncludesFinishedSession_ThenValueContinues()
    {
        // Act
        var value = WallboxCharger.GetTotalConsumedEnergy(currentValue: 105000m, sessionsEnergy: 105200m, currentSessionEnergy: 0m);

        // Assert
        Assert.Equal(105200m, value);
    }

    private static int CountSessionReads(StubHandler handler) =>
        handler.Requests.Count(request => request.Contains("/charger-charging-sessions", StringComparison.Ordinal));
}
