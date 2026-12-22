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

    [Fact]
    public async Task WhenTheSerialNumberChangesWhileTheServiceRuns_ThenTheServiceEndsWithoutAnotherRequest()
    {
        // Arrange: the polling interval is long, so that only the change can end the wait for the next poll.
        var (charger, handler) = TestCharger.Create(() => Task.FromResult("""{"status_id":194}"""));
        using var service = charger;
        charger.Email = "user@example.com";
        charger.Password = "password";
        charger.PollingInterval = TestTimeouts.Default;
        await charger.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => charger.Status == ServiceStatus.Running);
        var requestsBeforeChange = handler.Requests.Count;

        // Act
        charger.SerialNumber = "670000";
        await charger.ExecuteTask!.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(requestsBeforeChange, handler.Requests.Count);
        Assert.Equal((ServiceStatus.Stopped, WallboxCharger.RetiredMessage), (charger.Status, charger.StatusMessage));
    }
}
