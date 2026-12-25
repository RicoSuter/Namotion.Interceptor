using Namotion.Devices.ZWave.Tests.Testing;
using Namotion.ZWave;
using Namotion.ZWave.Transport;

namespace Namotion.Devices.ZWave.Tests;

public class ZWaveHubSettingsTests
{
    [Fact]
    public void WhenNoConnectionIsConfigured_ThenTheSettingsReportAnError()
    {
        // Arrange
        var hub = TestDevices.CreateHub();

        // Act
        var settings = ZWaveHubSettings.From(hub);

        // Assert
        Assert.NotNull(settings.Error);
    }

    [Theory]
    [InlineData("/dev/ttyACM0", "bridge", 3333)]
    [InlineData(null, "bridge", 0)]
    [InlineData(null, "bridge", 70000)]
    public void WhenTheConnectionIsAmbiguousOrThePortIsInvalid_ThenTheSettingsReportAnError(string? portName, string host, int port)
    {
        // Arrange
        var hub = TestDevices.CreateHub();
        hub.PortName = portName;
        hub.Host = host;
        hub.Port = port;

        // Act & Assert
        Assert.NotNull(ZWaveHubSettings.From(hub).Error);
    }

    [Fact]
    public void WhenASerialPortOrAHostIsConfigured_ThenTheMatchingTransportIsCreated()
    {
        // Arrange
        var serialHub = TestDevices.CreateHub();
        serialHub.PortName = " /dev/ttyACM0 ";
        var networkHub = TestDevices.CreateHub();
        networkHub.Host = "bridge";
        networkHub.Port = 3333;

        // Act
        var serial = ZWaveHubSettings.From(serialHub).CreateTransport();
        var network = ZWaveHubSettings.From(networkHub).CreateTransport();

        // Assert
        Assert.Equal("/dev/ttyACM0", Assert.IsType<SerialTransport>(serial).PortName);
        Assert.Equal(("bridge", 3333), (Assert.IsType<TcpTransport>(network).Host, ((TcpTransport)network).Port));
    }

    [Fact]
    public void WhenNodesAreHiddenAndConfigurationsApply_ThenEveryOtherNodeIsActive()
    {
        // Arrange
        var hub = TestDevices.CreateHub();
        hub.PortName = "/dev/ttyACM0";
        hub.DeviceConfigurations = new() { [9] = new() { IsHidden = true }, [20] = new() { Name = "Plug" } };

        // Act
        var options = ZWaveHubSettings.From(hub).CreateOptions(appliesConfigurations: true, nodeCache: null, TimeProvider.System);

        // Assert
        Assert.NotNull(options.ActiveNodeIds);
        Assert.Equal(231, options.ActiveNodeIds.Count);
        Assert.DoesNotContain((byte)9, options.ActiveNodeIds);
        Assert.Contains((byte)20, options.ActiveNodeIds);
    }

    [Fact]
    public void WhenConfigurationsDoNotApplyOrNothingIsHidden_ThenEveryNodeIsActive()
    {
        // Arrange
        var hub = TestDevices.CreateHub();
        hub.PortName = "/dev/ttyACM0";
        hub.DeviceConfigurations = new() { [9] = new() { IsHidden = true } };

        // Act
        var options = ZWaveHubSettings.From(hub).CreateOptions(appliesConfigurations: false, nodeCache: null, TimeProvider.System);

        // Assert
        Assert.Null(options.ActiveNodeIds);
    }

    [Fact]
    public void WhenTheOptionsAreCreated_ThenTheSdkOptionsAreTakenOver()
    {
        // Arrange
        var hub = TestDevices.CreateHub();
        hub.PortName = "/dev/ttyACM0";
        hub.ConfigureLifeline = false;
        hub.SetWakeUpDestination = false;

        // Act
        var options = ZWaveHubSettings.From(hub).CreateOptions(appliesConfigurations: true, nodeCache: null, TimeProvider.System);

        // Assert
        Assert.False(options.ConfigureLifeline);
        Assert.False(options.SetWakeUpDestination);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhenTheOptionsAreCreated_ThenReadLinkDiagnosticsIsTakenOver(bool readLinkDiagnostics)
    {
        // Arrange
        var hub = TestDevices.CreateHub();
        hub.PortName = "/dev/ttyACM0";
        hub.ReadLinkDiagnostics = readLinkDiagnostics;

        // Act
        var options = ZWaveHubSettings.From(hub).CreateOptions(appliesConfigurations: true, nodeCache: null, TimeProvider.System);

        // Assert
        Assert.Equal(readLinkDiagnostics, options.ReadLinkDiagnostics);
    }

    [Fact]
    public void WhenAHubIsCreated_ThenItReadsLinkDiagnostics()
    {
        // Act
        var hub = TestDevices.CreateHub();

        // Assert
        Assert.True(hub.ReadLinkDiagnostics);
    }

    [Fact]
    public void WhenReadLinkDiagnosticsChanges_ThenTheSettingsAreNotEqual()
    {
        // Arrange
        var hub = TestDevices.CreateHub();
        hub.PortName = "/dev/ttyACM0";
        var before = ZWaveHubSettings.From(hub);

        // Act
        hub.ReadLinkDiagnostics = false;
        var after = ZWaveHubSettings.From(hub);

        // Assert
        Assert.NotEqual(before, after);
    }

    [Fact]
    public void WhenOnlyANameChanges_ThenTheSettingsStayEqualAndHidingADeviceChangesThem()
    {
        // Arrange
        var hub = TestDevices.CreateHub();
        hub.PortName = "/dev/ttyACM0";
        var before = ZWaveHubSettings.From(hub);

        // Act
        hub.DeviceConfigurations = new() { [20] = new() { Name = "Plug" } };
        var renamed = ZWaveHubSettings.From(hub);
        hub.DeviceConfigurations = new() { [20] = new() { Name = "Plug", IsHidden = true } };
        var hidden = ZWaveHubSettings.From(hub);

        // Assert
        Assert.Equal(before, renamed);
        Assert.NotEqual(before, hidden);
    }

    [Theory]
    [InlineData(1, 3)]
    [InlineData(2, 6)]
    [InlineData(4, 24)]
    [InlineData(20, 300)]
    public void WhenConnectionsFailInARow_ThenTheReconnectDelayDoublesUpToFiveMinutes(int failureCount, int expectedSeconds)
    {
        // Act
        var delay = ZWaveHub.GetReconnectDelay(failureCount);

        // Assert
        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), delay);
    }
}
