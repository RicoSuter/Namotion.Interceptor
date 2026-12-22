using HomeBlaze.Abstractions;
using Namotion.Devices.Wallbox.Tests.Testing;
using Namotion.Interceptor.Testing;
using Xunit;

namespace Namotion.Devices.Wallbox.Tests;

public class WallboxChargerServiceTests
{
    [Fact]
    public async Task WhenTheServiceStarts_ThenItReadsTheStatusOnceUntilThePollingIntervalHasPassed()
    {
        // Arrange
        var statusReads = 0;
        var (charger, _) = TestCharger.Create(() =>
        {
            Interlocked.Increment(ref statusReads);
            return Task.FromResult("""{"status_id":194}""");
        });
        using var service = charger;
        charger.Email = "user@example.com";
        charger.Password = "password";
        charger.PollingInterval = TestTimeouts.Default;

        // Act: a second read would follow at once.
        await charger.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => charger.Status == ServiceStatus.Running);
        var secondRead = await Record.ExceptionAsync(() =>
            AsyncTestHelpers.WaitUntilAsync(() => Volatile.Read(ref statusReads) > 1, timeout: TimeSpan.FromMilliseconds(500)));
        await charger.StopAsync(CancellationToken.None);

        // Assert
        Assert.IsType<TimeoutException>(secondRead);
        Assert.Equal(1, statusReads);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenTheSerialNumberChangesWhileTheServiceRuns_ThenItPausesUntilTheNumberIsSetBackAndThenPollsAtOnce(bool isConfigurationApplied)
    {
        // Arrange: the polling interval is long, so that only the change back can end the wait for the next poll.
        var (charger, handler) = TestCharger.Create(() => Task.FromResult("""{"status_id":194}"""));
        using var service = charger;
        charger.Email = "user@example.com";
        charger.Password = "password";
        charger.PollingInterval = TimeSpan.FromHours(1);
        await charger.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => charger.Status == ServiceStatus.Running);
        var requestsBeforeChange = handler.Requests.Count;

        // Act: the change back with the configuration applied is what a failed save of the new number does, and the applied configuration
        // can make the service connect once more.
        charger.SerialNumber = "670000";
        var whilePaused = (charger.Status, charger.StatusMessage, charger.LastUpdated);
        var ending = await Record.ExceptionAsync(() => charger.ExecuteTask!.WaitAsync(TimeSpan.FromMilliseconds(500)));
        var requestsWhilePaused = handler.Requests.Count;

        charger.SerialNumber = TestCharger.SerialNumber;
        if (isConfigurationApplied)
        {
            await charger.ApplyConfigurationAsync(CancellationToken.None);
        }

        await AsyncTestHelpers.WaitUntilAsync(() => charger.Status == ServiceStatus.Running && charger.LastUpdated is not null);
        await charger.StopAsync(CancellationToken.None);

        // Assert
        Assert.Equal((ServiceStatus.Stopped, WallboxCharger.PausedMessage, null), whilePaused);
        Assert.IsType<TimeoutException>(ending);
        Assert.Equal(requestsBeforeChange, requestsWhilePaused);
        Assert.All(TestCharger.GetRequestsWithoutSignIn(handler), request => Assert.Contains($"/{TestCharger.SerialNumber}", request));
    }
}
