using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave.Tests.CommandClasses;

public class ZWaveNumberTests
{
    [Theory]
    [InlineData(new byte[] { 0x00, 0xE6 }, 1, "23.0")]
    [InlineData(new byte[] { 0xFF, 0x38 }, 1, "-20.0")]
    [InlineData(new byte[] { 0x80 }, 0, "-128")]
    [InlineData(new byte[] { 0x7F, 0xFF, 0xFF, 0xFF }, 0, "2147483647")]
    [InlineData(new byte[] { 0x01, 0x02, 0x03 }, 2, "660.51")]
    public void WhenDecoding_ThenTheSignedValueIsDividedByThePrecision(byte[] value, int precision, string expected)
    {
        // Act
        var number = ZWaveNumber.Decode(value, precision);

        // Assert
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), number);
    }

    [Theory]
    [InlineData(new byte[] { }, 0)]
    [InlineData(new byte[] { 0x01, 0x02, 0x03, 0x04, 0x05 }, 0)]
    [InlineData(new byte[] { 0x01 }, 8)]
    public void WhenTheSizeOrPrecisionIsInvalid_ThenNullIsReturned(byte[] value, int precision)
    {
        // Act
        var number = ZWaveNumber.Decode(value, precision);

        // Assert
        Assert.Null(number);
    }

    [Theory]
    [InlineData("21.5", new byte[] { 0x00, 0xD7 }, 1)]
    [InlineData("0.5", new byte[] { 0x05 }, 1)]
    [InlineData("-1.25", new byte[] { 0x83 }, 2)]
    [InlineData("22", new byte[] { 0x16 }, 0)]
    [InlineData("1234567.891", new byte[] { 0x49, 0x96, 0x02, 0xD3 }, 3)]
    [InlineData("1.123456789", new byte[] { 0x00, 0xAB, 0x6D, 0x08 }, 7)]
    [InlineData("300000000.5", new byte[] { 0x11, 0xE1, 0xA3, 0x01 }, 0)]
    [InlineData("-2147483648", new byte[] { 0x80, 0x00, 0x00, 0x00 }, 0)]
    [InlineData("2147483647.4", new byte[] { 0x7F, 0xFF, 0xFF, 0xFF }, 0)]
    [InlineData("1059.6736344614578", new byte[] { 0x3F, 0x29, 0x56, 0x22 }, 6)]
    [InlineData("-1059.6736344614578", new byte[] { 0xC0, 0xD6, 0xA9, 0xDE }, 6)]
    [InlineData("1.00000001", new byte[] { 0x01 }, 0)]
    [InlineData("0.00000001", new byte[] { 0x00 }, 0)]
    public void WhenEncoding_ThenTheSmallestPrecisionAndSizeAreUsed(string value, byte[] expected, byte expectedPrecision)
    {
        // Act
        var bytes = ZWaveNumber.Encode(decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture), out var precision);

        // Assert
        Assert.Equal(expected, bytes);
        Assert.Equal(expectedPrecision, precision);
    }

    [Theory]
    [InlineData("3000000000")]
    [InlineData("2147483647.5")]
    [InlineData("-2147483648.5")]
    [InlineData("79228162514264337593543950335")]
    [InlineData("-79228162514264337593543950335")]
    public void WhenAValueDoesNotFitFourBytes_ThenEncodingFails(string value)
    {
        // Act & Assert
        Assert.Throws<ArgumentOutOfRangeException>(() => ZWaveNumber.Encode(decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture), out _));
    }
}
