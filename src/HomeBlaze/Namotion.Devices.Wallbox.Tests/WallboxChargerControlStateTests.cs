using HomeBlaze.Abstractions.Devices.Energy;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.Wallbox.Model;
using Namotion.Devices.Wallbox.Tests.Testing;
using Xunit;

namespace Namotion.Devices.Wallbox.Tests;

public class WallboxChargerControlStateTests
{
    [Fact]
    public void WhenTheChargerIsNotConnected_ThenWhetherItIsPausedAndFollowsCommandsIsUnknown()
    {
        // Arrange
        var charger = CreateCharger();
        charger.ApplyStatus(new ChargerStatusResponse { StatusId = 182 });

        // Act: as after a poll that failed, which keeps the last status.
        charger.IsConnected = false;

        // Assert
        Assert.Equal((null, null), (charger.IsPaused, charger.ControlStatus));
    }

    [Theory]
    [InlineData(0, null, null)]
    [InlineData(999, null, null)]
    [InlineData(14, null, VehicleChargerControlStatus.Error)]
    [InlineData(161, false, VehicleChargerControlStatus.Available)]
    [InlineData(164, false, VehicleChargerControlStatus.Available)]
    [InlineData(165, null, VehicleChargerControlStatus.Locked)]
    [InlineData(210, null, VehicleChargerControlStatus.Locked)]
    [InlineData(166, null, VehicleChargerControlStatus.Updating)]
    [InlineData(177, false, VehicleChargerControlStatus.SelfControlled)]
    [InlineData(182, true, VehicleChargerControlStatus.Available)]
    [InlineData(180, false, VehicleChargerControlStatus.Available)]
    [InlineData(183, false, VehicleChargerControlStatus.WaitingForPower)]
    [InlineData(185, false, VehicleChargerControlStatus.WaitingForPower)]
    [InlineData(187, false, VehicleChargerControlStatus.Error)]
    [InlineData(188, false, VehicleChargerControlStatus.Error)]
    [InlineData(189, false, VehicleChargerControlStatus.SelfControlled)]
    [InlineData(194, false, VehicleChargerControlStatus.Available)]
    public void WhenAStatusIsReported_ThenItTellsWhetherTheChargerFollowsCommands(int statusId, bool? isPaused, VehicleChargerControlStatus? expected)
    {
        // Arrange
        var charger = CreateCharger();

        // Act
        charger.ApplyStatus(new ChargerStatusResponse { StatusId = statusId });

        // Assert
        Assert.Equal((isPaused, expected), (charger.IsPaused, charger.ControlStatus));
    }

    [Theory]
    [InlineData(194, 0, true, VehicleChargerControlStatus.SelfControlled)]
    [InlineData(182, 0, true, VehicleChargerControlStatus.SelfControlled)]
    [InlineData(183, 0, true, VehicleChargerControlStatus.SelfControlled)]
    [InlineData(182, 1, false, VehicleChargerControlStatus.Locked)]
    [InlineData(194, 1, true, VehicleChargerControlStatus.Locked)]
    [InlineData(194, 0, false, VehicleChargerControlStatus.Available)]
    public void WhenEcoSmartOrTheLockIsOn_ThenTheChargerDoesNotFollowCommands(
        int statusId, int locked, bool isEcoSmartEnabled, VehicleChargerControlStatus expected)
    {
        // Arrange
        var charger = CreateCharger();

        // Act
        charger.ApplyStatus(new ChargerStatusResponse
        {
            StatusId = statusId,
            ConfigData = new ChargerConfiguration { Locked = locked, Ecosmart = new ChargerEcoSmart { IsEnabled = isEcoSmartEnabled } }
        });

        // Assert
        Assert.Equal(expected, charger.ControlStatus);
    }

    private static WallboxCharger CreateCharger() =>
        new(new StubHttpClientFactory(new StubHandler(_ => "{}")), NullLogger<WallboxCharger>.Instance);
}
