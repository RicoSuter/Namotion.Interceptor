using Namotion.ZWave.Diagnostics;

namespace Namotion.ZWave.Tests.Diagnostics;

public class ZWaveRssiTests
{
    [Theory]
    [InlineData(-128, -128, false, false, "-128 dBm")]
    [InlineData(-71, -71, false, false, "-71 dBm")]
    [InlineData(10, 10, false, false, "10 dBm")]
    [InlineData(11, null, false, false, "Not available")]
    [InlineData(50, null, false, false, "Not available")]
    [InlineData(124, null, false, false, "Not available")]
    [InlineData(126, null, true, false, "Receiver saturated")]
    [InlineData(125, null, false, true, "No signal detected")]
    [InlineData(127, null, false, false, "Not available")]
    public void WhenAValueIsGiven_ThenDbmFlagsAndTextFollowIt(sbyte value, int? expectedDbm, bool saturated, bool noSignal, string expectedText)
    {
        // Act
        var rssi = new ZWaveRssi(value);

        // Assert
        Assert.Equal(expectedDbm, rssi.Dbm);
        Assert.Equal(saturated, rssi.IsReceiverSaturated);
        Assert.Equal(noSignal, rssi.IsNoSignalDetected);
        Assert.Equal(expectedText, rssi.ToString());
    }

    [Fact]
    public void WhenTheTextOfAMeasuredValueIsTakenTwice_ThenItIsTheSameInstance()
    {
        // Arrange
        var rssi = new ZWaveRssi(-71);

        // Act
        var first = rssi.ToString();
        var second = rssi.ToString();

        // Assert
        Assert.Same(first, second);
    }
}
