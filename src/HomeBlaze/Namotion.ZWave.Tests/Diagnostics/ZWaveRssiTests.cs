using Namotion.ZWave.Diagnostics;

namespace Namotion.ZWave.Tests.Diagnostics;

public class ZWaveRssiTests
{
    [Fact]
    public void WhenValueIsDbm_ThenDbmAndTextShowIt()
    {
        // Arrange
        var rssi = new ZWaveRssi(-71);

        // Act & Assert
        Assert.Equal(-71, rssi.Dbm);
        Assert.False(rssi.IsReceiverSaturated);
        Assert.False(rssi.IsNoSignalDetected);
        Assert.Equal("-71 dBm", rssi.ToString());
    }

    [Fact]
    public void WhenValueIs126_ThenReceiverIsSaturatedAndHasNoDbm()
    {
        // Arrange
        var rssi = new ZWaveRssi(126);

        // Act & Assert
        Assert.Null(rssi.Dbm);
        Assert.True(rssi.IsReceiverSaturated);
        Assert.Equal("Receiver saturated", rssi.ToString());
    }

    [Fact]
    public void WhenValueIs125_ThenNoSignalIsDetectedAndHasNoDbm()
    {
        // Arrange
        var rssi = new ZWaveRssi(125);

        // Act & Assert
        Assert.Null(rssi.Dbm);
        Assert.True(rssi.IsNoSignalDetected);
        Assert.Equal("No signal detected", rssi.ToString());
    }

    [Fact]
    public void WhenValueIs127_ThenItIsNotAvailableAndHasNoDbm()
    {
        // Arrange
        var rssi = new ZWaveRssi(127);

        // Act & Assert
        Assert.Null(rssi.Dbm);
        Assert.False(rssi.IsReceiverSaturated);
        Assert.False(rssi.IsNoSignalDetected);
        Assert.Equal("Not available", rssi.ToString());
    }
}
