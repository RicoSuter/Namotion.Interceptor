using Xunit;
using Namotion.Devices.Shelly.Bluetooth;

namespace Namotion.Devices.Shelly.Tests.Bluetooth;

public class ShellyBluetoothAddressTests
{
    [Theory]
    [InlineData("7C:C6:B6:12:34:56")]
    [InlineData("7c:c6:b6:12:34:56")]
    [InlineData("7C-C6-B6-12-34-56")]
    [InlineData("7cc6b6123456")]
    [InlineData(" 7C:C6:B6:12:34:56 ")]
    public void WhenAddressIsSixHexBytes_ThenItIsNormalizedToUpperCaseWithColons(string value)
    {
        // Act
        var isValid = ShellyBluetoothAddress.TryNormalize(value, out var normalizedAddress);

        // Assert
        Assert.True(isValid);
        Assert.Equal("7C:C6:B6:12:34:56", normalizedAddress);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("7C:C6:B6:12:34")]
    [InlineData("7C:C6:B6:12:34:5G")]
    [InlineData("7C.C6.B6.12.34.56")]
    [InlineData("7C:C6:B6:12:34:56:78")]
    [InlineData("7CC6B612345")]
    [InlineData("+C:C6:B6:12:34:56")]
    public void WhenAddressIsNotSixHexBytes_ThenItIsRejected(string? value)
    {
        // Act
        var isValid = ShellyBluetoothAddress.TryNormalize(value, out var normalizedAddress);

        // Assert
        Assert.False(isValid);
        Assert.Null(normalizedAddress);
    }

    [Fact]
    public void WhenAddressIsParsed_ThenBytesAreInTextOrder()
    {
        // Arrange
        var bytes = new byte[ShellyBluetoothAddress.ByteLength];

        // Act
        var isValid = ShellyBluetoothAddress.TryParse("54:48:e6:8f:80:a5", bytes);

        // Assert
        Assert.True(isValid);
        Assert.Equal(Convert.FromHexString("5448E68F80A5"), bytes);
    }

    [Fact]
    public void WhenFormatGetsNotSixBytes_ThenItThrows()
    {
        // Act & Assert
        Assert.Throws<ArgumentException>(() => ShellyBluetoothAddress.Format(new byte[5]));
    }
}
