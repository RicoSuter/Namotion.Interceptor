using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.Wallbox.Tests.Testing;
using Xunit;

namespace Namotion.Devices.Wallbox.Tests;

public class WallboxChargerCommandFailureTests
{
    private const string SerialNumber = "100001";

    [Theory]
    [InlineData("pause")]
    [InlineData("resume")]
    [InlineData("current")]
    public async Task WhenTheCloudIsUnreachable_ThenTheCommandThrowsInvalidOperation(string command)
    {
        // Arrange
        var failure = new HttpRequestException("No route to host.");
        var charger = await CreateChargerAsync(onCommand: () => throw failure);

        // Act
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => SendAsync(charger, command, CancellationToken.None));

        // Assert
        Assert.Same(failure, exception.InnerException);
    }

    [Theory]
    [InlineData("pause")]
    [InlineData("resume")]
    [InlineData("current")]
    public async Task WhenTheCommandTimesOut_ThenItThrowsInvalidOperation(string command)
    {
        // Arrange
        var charger = await CreateChargerAsync(onCommand: () => throw new TaskCanceledException("The request timed out."));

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
        var charger = await CreateChargerAsync(onCommand: () => Cancel(cancellation));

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
        var charger = await CreateChargerAsync(onStatusRead: () =>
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
        var charger = await CreateChargerAsync(onStatusRead: () =>
        {
            statusReads++;
            throw new TaskCanceledException("The request timed out.");
        });

        // Act
        await charger.SetMaximumChargingCurrentAsync(10, CancellationToken.None);

        // Assert
        Assert.Equal(1, statusReads);
    }

    [Fact]
    public async Task WhenTheCallerCancelsTheStatusReadAfterTheCommand_ThenItThrowsOperationCanceled()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        var charger = await CreateChargerAsync(onStatusRead: () => Cancel(cancellation));

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => charger.SetMaximumChargingCurrentAsync(10, cancellation.Token));
    }

    private static Task SendAsync(WallboxCharger charger, string command, CancellationToken cancellationToken) => command switch
    {
        "pause" => charger.PauseChargingAsync(cancellationToken),
        "resume" => charger.ResumeChargingAsync(cancellationToken),
        _ => charger.SetMaximumChargingCurrentAsync(10, cancellationToken)
    };

    private static void Cancel(CancellationTokenSource cancellation)
    {
        cancellation.Cancel();
        cancellation.Token.ThrowIfCancellationRequested();
    }

    private static async Task<WallboxCharger> CreateChargerAsync(Action? onCommand = null, Action? onStatusRead = null)
    {
        var tokenExpiration = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeMilliseconds();
        var signInJson = """{"data":{"attributes":{"token":"test-token","ttl":""" + tokenExpiration + "}}}";
        var clientFactory = new StubHttpClientFactory(new StubHandler(request =>
        {
            switch (request.RequestUri!.AbsoluteUri)
            {
                case "https://user-api.wall-box.com/users/signin":
                    return signInJson;
                case $"https://api.wall-box.com/chargers/status/{SerialNumber}":
                    onStatusRead?.Invoke();
                    return """{"status_id":194}""";
                case $"https://api.wall-box.com/v2/charger/{SerialNumber}":
                case $"https://api.wall-box.com/v3/chargers/{SerialNumber}/remote-action":
                    onCommand?.Invoke();
                    return "{}";
                case var uri:
                    throw new InvalidOperationException($"Unexpected request to {uri}.");
            }
        }));

        var charger = new WallboxCharger(clientFactory, NullLogger<WallboxCharger>.Instance) { SerialNumber = SerialNumber };
        await charger.AnswerOnceAsync(new WallboxClient(clientFactory, "user@example.com", "password"));
        return charger;
    }
}
