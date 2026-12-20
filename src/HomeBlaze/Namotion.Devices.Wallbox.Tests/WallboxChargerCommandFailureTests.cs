using Namotion.Devices.Wallbox.Tests.Testing;
using Xunit;

namespace Namotion.Devices.Wallbox.Tests;

public class WallboxChargerCommandFailureTests
{
    [Theory]
    [InlineData("pause")]
    [InlineData("resume")]
    [InlineData("current")]
    public async Task WhenTheCloudIsUnreachable_ThenTheCommandThrowsInvalidOperation(string command)
    {
        // Arrange
        var failure = new HttpRequestException("No route to host.");
        var (charger, _) = await TestCharger.CreateAnsweredAsync(Status, sendCommand: () => throw failure);

        // Act
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => SendAsync(charger, command, CancellationToken.None));

        // Assert
        Assert.Same(failure, exception.InnerException);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("<html></html>")]
    [InlineData("""{"data":{"attributes":{"token":"test-token","ttl":"soon"}}}""")]
    public async Task WhenTheSignInAnswersWithAnUnexpectedBody_ThenTheCommandThrowsInvalidOperation(string body)
    {
        // Arrange
        var (charger, _) = await TestCharger.CreateAnsweredAsync(Status);
        charger.SetClient(new WallboxClient(new StubHttpClientFactory(new StubHandler(_ => body)), "user@example.com", "password"));

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() => charger.PauseChargingAsync(CancellationToken.None));
    }

    [Theory]
    [InlineData("pause")]
    [InlineData("resume")]
    [InlineData("current")]
    public async Task WhenTheCommandTimesOut_ThenItThrowsInvalidOperation(string command)
    {
        // Arrange
        var (charger, _) = await TestCharger.CreateAnsweredAsync(Status, sendCommand: () => throw new TaskCanceledException("The request timed out."));

        // Act
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => SendAsync(charger, command, CancellationToken.None));

        // Assert
        Assert.IsType<TaskCanceledException>(exception.InnerException);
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
            () => SendAsync(charger, command, cancellation.Token));
    }

    [Theory]
    [InlineData("pause")]
    [InlineData("resume")]
    [InlineData("current")]
    public async Task WhenTheStatusReadAfterTheCommandFails_ThenTheCommandSucceeds(string command)
    {
        // Arrange
        var statusReads = 0;
        var (charger, _) = await TestCharger.CreateAnsweredAsync(() =>
        {
            statusReads++;
            throw new HttpRequestException("No route to host.");
        });

        // Act
        await SendAsync(charger, command, CancellationToken.None);

        // Assert
        Assert.Equal(1, statusReads);
    }

    [Fact]
    public async Task WhenTheStatusReadAfterTheCommandTimesOut_ThenTheCommandSucceeds()
    {
        // Arrange
        var statusReads = 0;
        var (charger, _) = await TestCharger.CreateAnsweredAsync(() =>
        {
            statusReads++;
            throw new TaskCanceledException("The request timed out.");
        });

        // Act
        await charger.SetChargingCurrentLimitAsync(10, CancellationToken.None);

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

    private static Task SendAsync(WallboxCharger charger, string command, CancellationToken cancellationToken) => command switch
    {
        "pause" => charger.PauseChargingAsync(cancellationToken),
        "resume" => charger.ResumeChargingAsync(cancellationToken),
        _ => charger.SetChargingCurrentLimitAsync(10, cancellationToken)
    };

    private static Task<string> Status() => Task.FromResult("""{"status_id":194}""");

    private static Task<string> Cancel(CancellationTokenSource cancellation)
    {
        cancellation.Cancel();
        cancellation.Token.ThrowIfCancellationRequested();
        return Status();
    }
}
