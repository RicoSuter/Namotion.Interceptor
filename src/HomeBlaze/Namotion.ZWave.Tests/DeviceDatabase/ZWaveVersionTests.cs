using System.Globalization;
using Namotion.ZWave.DeviceDatabase;

namespace Namotion.ZWave.Tests.DeviceDatabase;

public class ZWaveVersionTests
{
    [Theory]
    [InlineData("1.31", 1, 31, 0)]
    [InlineData("255.255", 255, 255, 0)]
    [InlineData("7.18.3", 7, 18, 3)]
    [InlineData("4", 4, 0, 0)]
    [InlineData("0.0", 0, 0, 0)]
    [InlineData("10.200.0", 10, 200, 0)]
    public void WhenParsingAVersion_ThenMissingPartsAreZero(string text, int major, int minor, int patch)
    {
        // Act
        var parsed = ZWaveVersion.TryParse(text, out var version);

        // Assert
        Assert.True(parsed);
        Assert.Equal(new ZWaveVersion((byte)major, (byte)minor, (byte)patch), version);
    }

    [Theory]
    [InlineData("")]
    [InlineData("1.")]
    [InlineData("1.2.3.4")]
    [InlineData("256.0")]
    [InlineData("a.b")]
    [InlineData("-1.0")]
    [InlineData("1.08")]
    [InlineData("01.0")]
    [InlineData("1.00")]
    [InlineData("1.2\0")]
    [InlineData("1.2 ")]
    [InlineData(" 1.2")]
    [InlineData("+1.2")]
    [InlineData("1.0001")]
    public void WhenAVersionIsInvalid_ThenParsingFails(string text)
    {
        // Act
        var parsed = ZWaveVersion.TryParse(text, out _);

        // Assert
        Assert.False(parsed);
    }

    [Fact]
    public void WhenParsingAValidVersion_ThenParseReturnsIt()
    {
        // Act
        var version = ZWaveVersion.Parse("7.18.3");

        // Assert
        Assert.Equal(new ZWaveVersion(7, 18, 3), version);
    }

    [Fact]
    public void WhenParsingAnInvalidVersion_ThenParseThrows()
    {
        // Act & Assert
        Assert.Throws<FormatException>(() => ZWaveVersion.Parse("1.256"));
    }

    [Fact]
    public void WhenParsingThroughIParsable_ThenTheVersionIsParsed()
    {
        // Act
        var parsed = ParseGeneric<ZWaveVersion>("1.31");
        var failed = TryParseGeneric<ZWaveVersion>("x", out _);

        // Assert
        Assert.Equal(new ZWaveVersion(1, 31), parsed);
        Assert.False(failed);
    }

    [Fact]
    public void WhenComparingVersions_ThenEachPartComparesAsANumber()
    {
        // Arrange
        var newer = new ZWaveVersion(1, 31, 0);
        var older = new ZWaveVersion(1, 4, 0);

        // Act
        var comparison = newer.CompareTo(older);

        // Assert
        Assert.True(comparison > 0);
        Assert.True(newer > older);
        Assert.Equal("1.31", newer.ToString());
        Assert.Equal("7.18.3", new ZWaveVersion(7, 18, 3).ToString());
    }

    private static T ParseGeneric<T>(string text) where T : IParsable<T> => T.Parse(text, CultureInfo.InvariantCulture);

    private static bool TryParseGeneric<T>(string text, out T? result) where T : IParsable<T> => T.TryParse(text, CultureInfo.InvariantCulture, out result);
}
