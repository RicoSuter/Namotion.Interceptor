using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.Wallbox.Model;
using Namotion.Devices.Wallbox.Tests.Testing;
using Xunit;

namespace Namotion.Devices.Wallbox.Tests;

public class WallboxChargerCurrentTests
{
    private const string SerialNumber = "100001";

    [Theory]
    [InlineData(3, 3)]
    [InlineData(1, 1)]
    [InlineData(0, null)]
    [InlineData(null, null)]
    public void WhenStatusReportsTheMode_ThenItIsTheNumberOfPhases(int? currentMode, int? expectedPhases)
    {
        // Arrange
        var charger = CreateCharger(out _);

        // Act
        charger.ApplyStatus(new ChargerStatusResponse { StatusId = 194, CurrentMode = currentMode });

        // Assert
        Assert.Equal(expectedPhases, charger.ChargingPhases);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(17)]
    public async Task WhenCurrentIsOutsideTheRange_ThenItThrows(int amperes)
    {
        // Arrange
        var charger = CreateCharger(out var handler);
        await charger.AnswerOnceAsync(CreateClient(handler));
        charger.ApplyStatus(new ChargerStatusResponse { StatusId = 194, MaxAvailablePower = 16 });

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => charger.SetChargingCurrentLimitAsync(amperes, CancellationToken.None));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task WhenMaximumAvailableCurrentIsUnknown_ThenUpTo32AmperesAreAllowed()
    {
        // Arrange
        var charger = CreateCharger(out var handler);
        await charger.AnswerOnceAsync(CreateClient(handler));

        // Act
        await charger.SetChargingCurrentLimitAsync(32, CancellationToken.None);

        // Assert
        Assert.Contains(handler.Requests, request => request.EndsWith("{\"maxChargingCurrent\":32}"));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => charger.SetChargingCurrentLimitAsync(33, CancellationToken.None));
    }

    [Fact]
    public async Task WhenCurrentIsSet_ThenItIsSentAndTheStatusIsRead()
    {
        // Arrange
        var charger = CreateCharger(out var handler);
        await charger.AnswerOnceAsync(CreateClient(handler));

        // Act
        await charger.SetChargingCurrentLimitAsync(10, CancellationToken.None);

        // Assert
        var requests = handler.Requests.Where(request => !request.Contains("signin")).ToArray();
        Assert.Equal(
            [
                $"PUT https://api.wall-box.com/v2/charger/{SerialNumber} {{\"maxChargingCurrent\":10}}",
                $"GET https://api.wall-box.com/chargers/status/{SerialNumber}"
            ],
            requests);
    }

    [Fact]
    public async Task WhenTheMinimumAvailableCurrentIsSet_ThenItIsAccepted()
    {
        // Arrange: it is known before the first status.
        var charger = CreateCharger(out var handler);
        var minimum = charger.MinimumAvailableChargingCurrent;
        await charger.AnswerOnceAsync(CreateClient(handler));

        // Act
        await charger.SetChargingCurrentLimitAsync((int)minimum!.Value, CancellationToken.None);

        // Assert
        Assert.Equal(6m, minimum);
        Assert.Contains(handler.Requests, request => request.EndsWith("{\"maxChargingCurrent\":6}"));
    }

    [Theory]
    [InlineData("pause")]
    [InlineData("resume")]
    [InlineData("current")]
    public async Task WhenChargerIsNotConnected_ThenTheCommandThrows(string command)
    {
        // Arrange
        var charger = CreateCharger(out _);
        await charger.AnswerOnceAsync(client: null!);

        // Act
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => command switch
        {
            "pause" => charger.PauseChargingAsync(CancellationToken.None),
            "resume" => charger.ResumeChargingAsync(CancellationToken.None),
            _ => charger.SetChargingCurrentLimitAsync(10, CancellationToken.None)
        });

        // Assert
        Assert.Contains("not connected", exception.Message);
    }

    private static WallboxCharger CreateCharger(out StubHandler handler)
    {
        handler = CreateHandler();
        return new WallboxCharger(new StubHttpClientFactory(handler), NullLogger<WallboxCharger>.Instance)
        {
            SerialNumber = SerialNumber
        };
    }

    private static WallboxClient CreateClient(StubHandler handler)
    {
        return new WallboxClient(new StubHttpClientFactory(handler), "user@example.com", "password");
    }

    private static StubHandler CreateHandler()
    {
        var tokenExpiration = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeMilliseconds();
        var signInJson = """{"data":{"attributes":{"token":"test-token","ttl":""" + tokenExpiration + "}}}";
        return new StubHandler(request => request.RequestUri!.AbsoluteUri switch
        {
            "https://user-api.wall-box.com/users/signin" => signInJson,
            var uri when uri == $"https://api.wall-box.com/chargers/status/{SerialNumber}" =>
                """{"status_id":194,"max_available_power":16,"current_mode":3}""",
            var uri when uri == $"https://api.wall-box.com/v2/charger/{SerialNumber}" => "{}",
            var uri => throw new InvalidOperationException($"Unexpected request to {uri}.")
        });
    }
}
