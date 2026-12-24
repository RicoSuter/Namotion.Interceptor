using System.Reflection;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Devices.Energy;
using Xunit;

namespace Namotion.Devices.Wallbox.Tests.Commands;

public class WallboxChargerOperationTests
{
    [Theory]
    [InlineData(nameof(WallboxCharger.UnlockAsync))]
    [InlineData(nameof(WallboxCharger.UnlockChargePortAsync))]
    [InlineData(nameof(WallboxCharger.ToggleChargePortLockAsync))]
    public void WhenAnOperationCanUnlock_ThenItRequiresConfirmation(string methodName)
    {
        // Act
        var attribute = typeof(WallboxCharger).GetMethod(methodName)!.GetCustomAttribute<OperationAttribute>();

        // Assert
        Assert.NotNull(attribute);
        Assert.True(attribute.RequiresConfirmation);
    }

    [Fact]
    public void WhenSettingTheChargingCurrentLimit_ThenNoConfirmationIsRequired()
    {
        // Act
        var attribute = typeof(IVehicleChargerCurrentLimitController).GetMethod(nameof(IVehicleChargerCurrentLimitController.SetChargingCurrentLimitAsync))!.GetCustomAttribute<OperationAttribute>();

        // Assert
        Assert.NotNull(attribute);
        Assert.False(attribute.RequiresConfirmation);
    }
}
