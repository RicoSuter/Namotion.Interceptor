using HomeBlaze.Abstractions;
using Namotion.Devices.Wallbox.Model;
using Namotion.Devices.Wallbox.Tests.Testing;
using Namotion.Interceptor.Testing;
using Xunit;

namespace Namotion.Devices.Wallbox.Tests.Commands;

public class WallboxChargerCommandFailureTests
{
    [Theory]
    [InlineData("pause", false)]
    [InlineData("resume", false)]
    [InlineData("current", false)]
    [InlineData("lock", false)]
    [InlineData("reboot", false)]
    [InlineData("pause", true)]
    [InlineData("resume", true)]
    [InlineData("current", true)]
    [InlineData("lock", true)]
    [InlineData("reboot", true)]
    public async Task WhenTheCloudIsUnreachableOrTimesOut_ThenTheCommandThrowsInvalidOperation(string command, bool timesOut)
    {
        // Arrange
        Exception failure = timesOut ? new TaskCanceledException("The request timed out.") : new HttpRequestException("No route to host.");
        var (charger, _) = await TestCharger.CreateAnsweredAsync(Status, sendCommand: () => throw failure);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => TestCharger.SendAsync(charger, command, CancellationToken.None));
        Assert.Same(failure, exception.InnerException);
    }

    [Theory]
    [InlineData("pause")]
    [InlineData("resume")]
    [InlineData("current")]
    [InlineData("lock")]
    [InlineData("unlock")]
    [InlineData("price")]
    [InlineData("icp")]
    [InlineData("ecosmart")]
    [InlineData("reboot")]
    [InlineData("firmware")]
    public async Task WhenTheChargerHasNoClient_ThenTheCommandThrowsInvalidOperationAndSendsNothing(string command)
    {
        // Arrange
        var (charger, handler) = await TestCharger.CreateAnsweredAsync(Status);
        charger.SetClient(null);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => TestCharger.SendAsync(charger, command, CancellationToken.None));
        Assert.Equal("The charger is not connected.", exception.Message);
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData("toggle-port")]
    [InlineData("lock-port")]
    [InlineData("unlock-port")]
    public async Task WhenAChargePortOperationRunsBeforeTheFirstAnswer_ThenItThrowsInvalidOperationAndSendsNothing(string command)
    {
        // Arrange
        var (charger, handler) = TestCharger.Create(Status);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => TestCharger.SendAsync(charger, command, CancellationToken.None));
        Assert.Contains($"{TestCharger.SerialNumber} has not answered yet", exception.Message);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task WhenTheServiceHasStopped_ThenLockingTheChargePortThrowsInvalidOperationAndSendsNothing()
    {
        // Arrange: while the vehicle charges, locking the charge port would send nothing anyway.
        var (charger, handler) = TestCharger.Create(Status);
        using var service = charger;
        charger.Email = "user@example.com";
        charger.Password = "password";
        charger.PollingInterval = TimeSpan.FromHours(1);
        await charger.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => charger.Status == ServiceStatus.Running && charger.IsConnected);
        await charger.StopAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => charger.Status == ServiceStatus.Stopped);
        var requestCount = handler.Requests.Count;

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => charger.LockChargePortAsync(CancellationToken.None));
        Assert.Equal("The charger is not connected.", exception.Message);
        Assert.Equal(requestCount, handler.Requests.Count);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("<html></html>")]
    [InlineData("""{"data":{"attributes":{"token":"test-token","ttl":"soon"}}}""")]
    [InlineData("""{"data":{"attributes":{"token":"test-token","ttl":99999999999999999}}}""")]
    [InlineData("""{"data":{"attributes":{"token":"test-token","ttl":4102444800000,"refresh_token":"r","refresh_token_ttl":"soon"}}}""")]
    public async Task WhenTheSignInAnswersWithAnUnexpectedBody_ThenTheCommandThrowsInvalidOperation(string body)
    {
        // Arrange
        var (charger, _) = await TestCharger.CreateAnsweredAsync(Status);
        charger.SetClient(TestCharger.CreateClient(new StubHandler(_ => body)));

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => charger.PauseChargingAsync(CancellationToken.None));
        Assert.Contains("unexpected body", exception.Message);
    }

    [Theory]
    [InlineData("pause")]
    [InlineData("resume")]
    [InlineData("current")]
    public async Task WhenTheCallerCancelsTheCommand_ThenItThrowsOperationCanceled(string command)
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        var (charger, _) = await TestCharger.CreateAnsweredAsync(Status, sendCommand: () => Cancel(cancellation));

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => TestCharger.SendAsync(charger, command, cancellation.Token));
    }

    [Theory]
    [InlineData("pause", false)]
    [InlineData("resume", false)]
    [InlineData("current", false)]
    [InlineData("lock", false)]
    [InlineData("reboot", false)]
    [InlineData("current", true)]
    public async Task WhenTheStatusReadAfterTheCommandFailsOrTimesOut_ThenTheCommandSucceeds(string command, bool timesOut)
    {
        // Arrange
        var statusReads = 0;
        var (charger, _) = await TestCharger.CreateAnsweredAsync(() =>
        {
            statusReads++;
            throw timesOut ? new TaskCanceledException("The request timed out.") : new HttpRequestException("No route to host.");
        });

        // Act
        await TestCharger.SendAsync(charger, command, CancellationToken.None);

        // Assert
        Assert.Equal(1, statusReads);
    }

    [Fact]
    public async Task WhenTheCallerCancelsTheStatusReadAfterTheCommand_ThenItThrowsOperationCanceled()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        var (charger, _) = await TestCharger.CreateAnsweredAsync(() => Cancel(cancellation));

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => charger.SetChargingCurrentLimitAsync(10, cancellation.Token));
    }

    [Fact]
    public async Task WhenApplyingTheStatusReadAfterACommandFails_ThenItsValuesAreClearedAndTheFailureIsWritten()
    {
        // Arrange
        var (charger, _) = await TestCharger.CreateAnsweredAsync(() => Task.FromResult("""{"status_id":194}"""));
        var modelWrite = PropertyWriteHook.Attach(charger, nameof(WallboxCharger.Model));
        modelWrite.RunAfterNextWrite(() => throw new InvalidOperationException("Write failed."));

        // Act
        await charger.PauseChargingAsync(CancellationToken.None);

        // Assert: the message is written last.
        await AsyncTestHelpers.WaitUntilAsync(() => charger.StatusMessage == "Write failed.");
        Assert.Equal(
            (false, ServiceStatus.Error, null, WallboxChargerStatus.Unknown),
            (charger.IsConnected, charger.Status, charger.LastUpdated, charger.ChargerStatus));
    }

    private static Task<string> Status() => Task.FromResult("""{"status_id":194}""");

    private static Task<string> Cancel(CancellationTokenSource cancellation)
    {
        cancellation.Cancel();
        cancellation.Token.ThrowIfCancellationRequested();
        return Status();
    }
}
