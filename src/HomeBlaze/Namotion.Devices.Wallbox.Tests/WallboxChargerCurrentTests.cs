using Namotion.Devices.Wallbox.Model;
using Namotion.Devices.Wallbox.Tests.Testing;
using Xunit;

namespace Namotion.Devices.Wallbox.Tests;

public class WallboxChargerCurrentTests
{
    [Theory]
    [InlineData(3)]
    [InlineData(1)]
    [InlineData(null)]
    public void WhenStatusReportsTheMode_ThenThePhasesOfTheVehicleAreUnknown(int? currentMode)
    {
        // Arrange: the mode is 3 at three-phase chargers also without a vehicle, so it describes the installation.
        var (charger, _) = TestCharger.Create(() => Task.FromResult("{}"));

        // Act
        charger.ApplyStatus(new ChargerStatusResponse { StatusId = 194, CurrentMode = currentMode });

        // Assert
        Assert.Null(charger.ChargingPhases);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(17)]
    public async Task WhenCurrentIsOutsideTheRange_ThenItThrows(int amperes)
    {
        // Arrange
        var (charger, handler) = await CreateAnsweredAsync();
        charger.ApplyStatus(new ChargerStatusResponse { StatusId = 194, MaxAvailablePower = 16 });

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => charger.SetChargingCurrentLimitAsync(amperes, CancellationToken.None));
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData(6, true)]
    [InlineData(32, true)]
    [InlineData(33, false)]
    public async Task WhenMaximumAvailableCurrentIsUnknown_ThenFrom6To32AmperesAreAccepted(int amperes, bool isAccepted)
    {
        // Arrange: the minimum is known before the first status.
        var (charger, handler) = await CreateAnsweredAsync();

        // Act
        var exception = await Record.ExceptionAsync(() => charger.SetChargingCurrentLimitAsync(amperes, CancellationToken.None));

        // Assert
        Assert.Equal(isAccepted, exception is null);
        Assert.Equal(isAccepted, handler.Requests.Any(request => request.EndsWith($"{{\"maxChargingCurrent\":{amperes}}}")));
        Assert.Equal(isAccepted ? null : typeof(ArgumentOutOfRangeException), exception?.GetType());
    }

    [Fact]
    public async Task WhenCurrentIsNotWhole_ThenItThrowsAndNothingIsSent()
    {
        // Arrange
        var (charger, handler) = await CreateAnsweredAsync();

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => charger.SetChargingCurrentLimitAsync(10.5m, CancellationToken.None));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task WhenCurrentIsSet_ThenItIsSentAndTheStatusIsRead()
    {
        // Arrange
        var (charger, handler) = await CreateAnsweredAsync();

        // Act
        await charger.SetChargingCurrentLimitAsync(10, CancellationToken.None);

        // Assert
        var requests = handler.Requests.Where(request => !request.Contains("signin")).ToArray();
        Assert.Equal(
            [
                $"PUT https://api.wall-box.com/v2/charger/{TestCharger.SerialNumber} {{\"maxChargingCurrent\":10}}",
                $"GET https://api.wall-box.com/chargers/status/{TestCharger.SerialNumber}"
            ],
            requests);
    }

    [Theory]
    [InlineData("pause")]
    [InlineData("resume")]
    [InlineData("current")]
    public async Task WhenChargerIsNotConnected_ThenTheCommandThrows(string command)
    {
        // Arrange
        var (charger, _) = await CreateAnsweredAsync();
        charger.SetClient(null!);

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

    private static Task<(WallboxCharger Charger, StubHandler Handler)> CreateAnsweredAsync() =>
        TestCharger.CreateAnsweredAsync(() => Task.FromResult("""{"status_id":194,"max_available_power":16,"current_mode":3}"""));
}
