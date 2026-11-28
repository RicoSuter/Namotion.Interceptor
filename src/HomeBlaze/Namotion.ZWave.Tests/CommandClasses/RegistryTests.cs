using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave.Tests.CommandClasses;

public class RegistryTests
{
    [Fact]
    public void WhenLookingUpASensorScale_ThenItHasItsUnit()
    {
        // Act
        var temperature = ZWaveSensorTypes.Get(0x01);
        var humidity = ZWaveSensorTypes.Get(0x05);

        // Assert
        Assert.Equal("Air temperature", temperature!.Label);
        Assert.Equal(new ZWaveScale(0x01, "Fahrenheit", "°F"), temperature.GetScale(0x01));
        Assert.Equal("%", humidity!.GetScale(0x00)!.Unit);
        Assert.Null(temperature.GetScale(0x07));
    }

    [Fact]
    public void WhenLookingUpAMeterScale_ThenScalesBeyondSevenAreIncluded()
    {
        // Act
        var electric = ZWaveMeterTypes.Get(0x01);

        // Assert
        Assert.Equal("Electric", electric!.Name);
        Assert.Equal("kVarh", electric.GetScale(8)!.Unit);
        Assert.Null(electric.GetScale(3)!.Unit);
    }

    [Theory]
    [InlineData(0x06, 0x16, "Door state", "Window/door is open", false)]
    [InlineData(0x06, 0x17, "Door state", "Window/door is closed", false)]
    [InlineData(0x05, 0x02, "Sensor status", "Water leak detected", true)]
    [InlineData(0x01, 0x02, "Sensor status", "Smoke detected", true)]
    [InlineData(0x02, 0x02, "Sensor status", "Carbon monoxide detected", true)]
    [InlineData(0x07, 0x08, "Motion sensor status", "Motion detection", true)]
    [InlineData(0x07, 0x03, "Cover status", "Tampering, product cover removed", true)]
    public void WhenLookingUpANotificationState_ThenItsVariableAndLabelAreFound(byte type, byte value, string variableName, string label, bool canBeIdle)
    {
        // Act
        var found = ZWaveNotificationTypes.Get(type)!.TryGetState(value, out var variable, out var state);

        // Assert
        Assert.True(found);
        Assert.Equal(variableName, variable!.Name);
        Assert.Equal(canBeIdle, variable.CanBeIdle);
        Assert.Equal(label, state!.Label);
    }

    [Fact]
    public void WhenLookingUpAnUnknownType_ThenNullIsReturned()
    {
        // Act
        var sensorType = ZWaveSensorTypes.Get(0xFE);
        var meterType = ZWaveMeterTypes.Get(0xFE);
        var notificationType = ZWaveNotificationTypes.Get(0xFE);

        // Assert
        Assert.Null(sensorType);
        Assert.Null(meterType);
        Assert.Null(notificationType);
    }

    [Fact]
    public void WhenListingTheTables_ThenEveryPortedEntryIsPresent()
    {
        // Act
        var counts = (ZWaveSensorTypes.All.Length, ZWaveMeterTypes.All.Length, ZWaveNotificationTypes.All.Length);

        // Assert
        Assert.Equal((88, 5, 22), counts);
    }
}
