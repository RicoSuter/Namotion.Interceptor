namespace Namotion.Devices.ZWave.Tests;

public class ZWaveSerialPortsTests
{
    [Fact]
    public void WhenPortsAreListed_ThenStablePathsComeFirstAndLegacySerialPortsAreLeftOut()
    {
        // Arrange
        (string, string?)[] byId = [("/dev/serial/by-id/usb-10c4_ea60-if00", "/dev/ttyUSB1"), ("/dev/serial/by-id/usb-0658_0200-if00", "/dev/ttyACM1")];
        string[] portNames = ["/dev/ttyS0", "/dev/ttyACM0", "/dev/ttyUSB0", "/dev/ttyACM0"];

        // Act
        var ports = ZWaveSerialPorts.Order(byId, portNames);

        // Assert
        Assert.Equal(new[] { "/dev/serial/by-id/usb-0658_0200-if00", "/dev/serial/by-id/usb-10c4_ea60-if00", "/dev/ttyACM0", "/dev/ttyUSB0" }, ports);
    }

    [Fact]
    public void WhenAStablePathLeadsToAPort_ThenThePortIsLeftOutAndEveryStablePathIsKept()
    {
        // Arrange
        (string, string?)[] byId =
        [
            ("/dev/serial/by-id/usb-0658_0200-if00", "/dev/ttyACM0"),
            ("/dev/serial/by-id/usb-0658_0200-if01", "/dev/ttyACM0")
        ];

        // Act
        var ports = ZWaveSerialPorts.Order(byId, ["/dev/ttyACM0", "/dev/ttyACM1"]);

        // Assert
        Assert.Equal(new[] { "/dev/serial/by-id/usb-0658_0200-if00", "/dev/serial/by-id/usb-0658_0200-if01", "/dev/ttyACM1" }, ports);
    }

    [Fact]
    public void WhenAStablePathCannotBeResolved_ThenItAndEveryPortAreListed()
    {
        // Act
        var ports = ZWaveSerialPorts.Order([("/dev/serial/by-id/usb-0658_0200-if00", null)], ["/dev/ttyACM0"]);

        // Assert
        Assert.Equal(new[] { "/dev/serial/by-id/usb-0658_0200-if00", "/dev/ttyACM0" }, ports);
    }

    [Fact]
    public void WhenALinkIsRelative_ThenItsTargetIsTheFullPathOfThePort()
    {
        // Creating a symbolic link needs a privilege on Windows.
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        // Arrange
        var directory = Directory.CreateTempSubdirectory("zwave-devices-tests-");
        try
        {
            var port = Path.Combine(directory.FullName, "ttyACM0");
            File.WriteAllText(port, string.Empty);
            var link = Path.Combine(directory.CreateSubdirectory("serial/by-id").FullName, "usb-0658_0200-if00");
            File.CreateSymbolicLink(link, "../../ttyACM0");

            // Act
            var target = ZWaveSerialPorts.FindTarget(link);

            // Assert
            Assert.Equal(port, target);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void WhenALinkDoesNotExist_ThenItHasNoTarget()
    {
        // Arrange
        var link = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));

        // Act
        var target = ZWaveSerialPorts.FindTarget(link);

        // Assert
        Assert.Null(target);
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
