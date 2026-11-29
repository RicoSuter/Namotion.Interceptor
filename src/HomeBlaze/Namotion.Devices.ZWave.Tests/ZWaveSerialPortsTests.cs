namespace Namotion.Devices.ZWave.Tests;

public class ZWaveSerialPortsTests
{
    [Fact]
    public void WhenPortsAreListed_ThenStablePathsComeFirstAndLegacySerialPortsAreLeftOut()
    {
        // Arrange
        string[] byId = ["/dev/serial/by-id/usb-10c4_ea60-if00", "/dev/serial/by-id/usb-0658_0200-if00"];
        string[] portNames = ["/dev/ttyS0", "/dev/ttyACM0", "/dev/ttyUSB0", "/dev/ttyACM0"];

        // Act
        var ports = ZWaveSerialPorts.Order(byId, portNames);

        // Assert
        Assert.Equal(new[] { "/dev/serial/by-id/usb-0658_0200-if00", "/dev/serial/by-id/usb-10c4_ea60-if00", "/dev/ttyACM0", "/dev/ttyUSB0" }, ports);
    }

    [Fact]
    public void WhenWindowsPortsAreListed_ThenTheyAreSortedAndKept()
    {
        // Act
        var ports = ZWaveSerialPorts.Order([], ["COM7", "COM3"]);

        // Assert
        Assert.Equal(new[] { "COM3", "COM7" }, ports);
    }

    [Fact]
    public void WhenPortsHaveNumbersOfDifferentLengths_ThenTheyAreSortedByTheirNumber()
    {
        // Act
        var ports = ZWaveSerialPorts.Order([], ["COM10", "COM3", "COM1", "/dev/ttyUSB10", "/dev/ttyUSB2"]);

        // Assert
        Assert.Equal(new[] { "/dev/ttyUSB2", "/dev/ttyUSB10", "COM1", "COM3", "COM10" }, ports);
    }
}
