using Namotion.ZWave.DeviceDatabase;

namespace Namotion.ZWave.Tests.DeviceDatabase;

public class ZWaveFirmwareVersionTests
{
    [Theory]
    [InlineData("1.31", 1, 31, 0)]
    [InlineData("255.255", 255, 255, 0)]
    [InlineData("7.18.3", 7, 18, 3)]
    [InlineData("4", 4, 0, 0)]
    public void WhenParsingAVersion_ThenMissingPartsAreZero(string text, int major, int minor, int patch)
    {
        // Act
        var parsed = ZWaveFirmwareVersion.TryParse(text, out var version);

        // Assert
        Assert.True(parsed);
        Assert.Equal(new ZWaveFirmwareVersion((byte)major, (byte)minor, (byte)patch), version);
    }

    [Theory]
    [InlineData("")]
    [InlineData("1.")]
    [InlineData("1.2.3.4")]
    [InlineData("256.0")]
    [InlineData("a.b")]
    [InlineData("-1.0")]
    public void WhenAVersionIsInvalid_ThenParsingFails(string text)
    {
        // Act
        var parsed = ZWaveFirmwareVersion.TryParse(text, out _);

        // Assert
        Assert.False(parsed);
    }

    [Fact]
    public void WhenComparingVersions_ThenEachPartComparesAsANumber()
    {
        // Arrange
        var newer = new ZWaveFirmwareVersion(1, 31, 0);
        var older = new ZWaveFirmwareVersion(1, 4, 0);

        // Act
        var comparison = newer.CompareTo(older);

        // Assert
        Assert.True(comparison > 0);
        Assert.True(newer > older);
        Assert.Equal("1.31", newer.ToString());
        Assert.Equal("7.18.3", new ZWaveFirmwareVersion(7, 18, 3).ToString());
    }
}
