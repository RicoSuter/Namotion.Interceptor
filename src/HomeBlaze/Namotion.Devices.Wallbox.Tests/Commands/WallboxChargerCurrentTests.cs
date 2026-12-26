using Namotion.Devices.Wallbox.Model;
using Namotion.Devices.Wallbox.Tests.Testing;
using Xunit;

namespace Namotion.Devices.Wallbox.Tests.Commands;

public class WallboxChargerCurrentTests
{
    [Fact]
    public void WhenStatusReportsTheMode_ThenThePhasesOfTheVehicleAreUnknown()
    {
        // Arrange: the mode is 3 at three-phase chargers also without a vehicle, so it describes the installation.
        var charger = TestCharger.CreateWithoutCloud();

        // Act
        charger.PostStatus(new ChargerStatusResponse { StatusId = 194, CurrentMode = 3 });

        // Assert
        Assert.Null(charger.ChargingPhases);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(17)]
    public async Task WhenCurrentIsOutsideTheRange_ThenItThrowsAndNothingIsSent(int amperes)
    {
        // Arrange
        var (charger, handler) = await CreateAnsweredAsync();
        charger.PostStatus(new ChargerStatusResponse { StatusId = 194, MaxAvailablePower = 16 });

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => charger.SetChargingCurrentLimitAsync(amperes, CancellationToken.None));
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData(6, true)]
    [InlineData(32, true)]
    [InlineData(33, false)]
    public async Task WhenTheMaximumChargingCurrentLimitIsUnknown_ThenFrom6To32AmperesAreAccepted(int amperes, bool isAccepted)
    {
        // Arrange: the answered status reports no maximum.
        var (charger, handler) = await CreateAnsweredAsync();

        // Act
        var exception = await Record.ExceptionAsync(() => charger.SetChargingCurrentLimitAsync(amperes, CancellationToken.None));

        // Assert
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
    public async Task WhenTheChargerHasNotAnswered_ThenAnInvalidCurrentThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var (charger, handler) = TestCharger.Create(() => Task.FromResult("""{"status_id":194}"""));

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => charger.SetChargingCurrentLimitAsync(5, CancellationToken.None));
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
        Assert.Equal(
            [
                $"PUT https://api.wall-box.com/v2/charger/{TestCharger.SerialNumber} {{\"maxChargingCurrent\":10}}",
                $"GET https://api.wall-box.com/chargers/status/{TestCharger.SerialNumber}"
            ],
            TestCharger.GetRequestsWithoutSignIn(handler));
    }

    private static Task<(WallboxCharger Charger, StubHandler Handler)> CreateAnsweredAsync() =>
        TestCharger.CreateAnsweredAsync(() => Task.FromResult("""{"status_id":194}"""));
}
