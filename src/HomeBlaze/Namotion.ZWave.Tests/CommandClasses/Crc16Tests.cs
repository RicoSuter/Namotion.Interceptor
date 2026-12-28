using System.Text;
using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave.Tests.CommandClasses;

public class Crc16Tests
{
    [Theory]
    [InlineData("", 0x1D0F)]
    [InlineData("A", 0x9479)]
    [InlineData("123456789", 0xE5CC)]
    public void WhenComputingTheChecksum_ThenItMatchesCrc16Ccitt(string input, int expected)
    {
        // Act
        var crc = Crc16.Compute(Encoding.ASCII.GetBytes(input));

        // Assert
        Assert.Equal(expected, crc);
    }
}
