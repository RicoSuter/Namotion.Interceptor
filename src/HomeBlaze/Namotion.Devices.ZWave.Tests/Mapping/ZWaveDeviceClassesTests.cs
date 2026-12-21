using Namotion.Devices.ZWave.Mapping;

namespace Namotion.Devices.ZWave.Tests.Mapping;

public class ZWaveDeviceClassesTests
{
    [Theory]
    [InlineData(0x09, 0x01, true)]
    [InlineData(0x11, 0x03, true)]
    [InlineData(0x11, 0x05, true)]
    [InlineData(0x11, 0x06, true)]
    [InlineData(0x11, 0x07, true)]
    [InlineData(0x11, 0x01, false)]
    [InlineData(0x10, 0x01, false)]
    public void WhenADeviceClassIsChecked_ThenOnlyWindowCoveringsAndMotorControlSwitchesAreMotorControl(byte generic, byte specific, bool expected)
    {
        // Act
        var isMotorControl = ZWaveDeviceClasses.IsMotorControl(generic, specific);

        // Assert
        Assert.Equal(expected, isMotorControl);
    }
}
