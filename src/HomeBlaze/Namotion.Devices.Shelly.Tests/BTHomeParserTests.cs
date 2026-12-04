using System.Security.Cryptography;
using Namotion.Devices.Shelly.Tests.Testing;
using Xunit;

namespace Namotion.Devices.Shelly.Tests;

public class BTHomeParserTests
{
    // The encryption test vector of https://bthome.io/encryption/.
    private static readonly byte[] VectorKey = Convert.FromHexString("231d39c1d7cc1ab1aee224cd096db932");
    private static readonly byte[] VectorMacAddress = Convert.FromHexString("5448E68F80A5");
    private static readonly byte[] VectorServiceData = Convert.FromHexString("41e445f3c9962b332211006c7c4519");

    private static BTHomeParseStatus Parse(string serviceDataHex, out BTHomePacket packet) =>
        BTHomeParser.TryParse(Convert.FromHexString(serviceDataHex), default, null, out packet);

    [Fact]
    public void WhenPacketHasBatteryObject_ThenBatteryIsRead()
    {
        // Act
        var status = Parse("400161", out var packet);

        // Assert
        Assert.Equal(BTHomeParseStatus.Parsed, status);
        Assert.Equal((byte)0x61, packet.BatteryPercent);
        Assert.Null(packet.PacketId);
        Assert.Null(packet.Counter);
        Assert.Empty(packet.ButtonEvents);
    }

    [Theory]
    [InlineData(0x00)]
    [InlineData(0x01)]
    [InlineData(0x02)]
    [InlineData(0x03)]
    [InlineData(0x04)]
    [InlineData(0x05)]
    [InlineData(0x06)]
    [InlineData(0x80)]
    [InlineData(0x81)]
    public void WhenPacketHasButtonObject_ThenItsEventIsRead(int buttonEvent)
    {
        // Act
        var status = BTHomeParser.TryParse(BTHomeTestPackets.Plain(7, 0x3A, (byte)buttonEvent), default, null, out var packet);

        // Assert
        Assert.Equal(BTHomeParseStatus.Parsed, status);
        Assert.Equal((byte)7, packet.PacketId);
        Assert.Equal(new[] { (byte)buttonEvent }, packet.ButtonEvents);
    }

    [Fact]
    public void WhenPacketHasRepeatedButtonObjects_ThenTheirEventsAreReadInOrder()
    {
        // Act
        var status = Parse("443A003A01", out var packet);

        // Assert
        Assert.Equal(BTHomeParseStatus.Parsed, status);
        Assert.Equal(new byte[] { 0x00, 0x01 }, packet.ButtonEvents);
    }

    [Theory]
    [InlineData("44530C48656C6C6F20576F726C6421" + "0164")]
    [InlineData("4454030102030164")]
    public void WhenPacketHasVariableLengthObject_ThenItIsReadPast(string serviceDataHex)
    {
        // Act
        var status = Parse(serviceDataHex, out var packet);

        // Assert
        Assert.Equal(BTHomeParseStatus.Parsed, status);
        Assert.Equal((byte)100, packet.BatteryPercent);
    }

    [Fact]
    public void WhenPacketHasSensorObjects_ThenTheyAreReadPast()
    {
        // Act
        var status = Parse("4400050164" + "02CA09" + "03BF13" + "2D01" + "3A01", out var packet);

        // Assert
        Assert.Equal(BTHomeParseStatus.Parsed, status);
        Assert.Equal((byte)5, packet.PacketId);
        Assert.Equal((byte)100, packet.BatteryPercent);
        Assert.Equal(new byte[] { 0x01 }, packet.ButtonEvents);
    }

    [Fact]
    public void WhenPacketHasUnknownObjectId_ThenParsingStopsAndKeepsTheObjectsBefore()
    {
        // Act
        var status = Parse("440164313A01", out var packet);

        // Assert
        Assert.Equal(BTHomeParseStatus.Parsed, status);
        Assert.Equal((byte)100, packet.BatteryPercent);
        Assert.Empty(packet.ButtonEvents);
    }

    [Theory]
    [InlineData("203A01")]
    [InlineData("603A01")]
    public void WhenVersionIsNotTwo_ThenPacketIsIgnored(string serviceDataHex)
    {
        // Act
        var status = Parse(serviceDataHex, out _);

        // Assert
        Assert.Equal(BTHomeParseStatus.UnsupportedVersion, status);
    }

    [Fact]
    public void WhenServiceDataIsEmpty_ThenItIsTruncated()
    {
        // Act
        var status = BTHomeParser.TryParse([], default, null, out _);

        // Assert
        Assert.Equal(BTHomeParseStatus.Truncated, status);
    }

    [Theory]
    [InlineData("4400013A")]
    [InlineData("440001")]
    [InlineData("4453")]
    [InlineData("4453050102")]
    public void WhenLastObjectIsTruncated_ThenObjectsBeforeItAreKept(string serviceDataHex)
    {
        // Act
        var status = Parse(serviceDataHex, out var packet);

        // Assert
        Assert.Equal(BTHomeParseStatus.Parsed, status);
        Assert.Empty(packet.ButtonEvents);
    }

    [Fact]
    public void WhenEncryptedPacketIsTooShort_ThenItIsTruncated()
    {
        // Arrange
        using var aes = new AesCcm(VectorKey);

        // Act
        var status = BTHomeParser.TryParse(Convert.FromHexString("4100010203040506"), VectorMacAddress, aes, out _);

        // Assert
        Assert.Equal(BTHomeParseStatus.Truncated, status);
    }

    [Fact]
    public void WhenTestVectorIsDecrypted_ThenItsObjectsAndCounterAreRead()
    {
        // Arrange
        using var aes = new AesCcm(VectorKey);
        var plaintext = new byte[VectorServiceData.Length - 9];

        // Act
        var isDecrypted = BTHomeParser.TryDecrypt(VectorServiceData, VectorMacAddress, aes, plaintext, out var counter);

        // Assert
        Assert.True(isDecrypted);
        Assert.Equal(Convert.FromHexString("02ca0903bf13"), plaintext);
        Assert.Equal(0x00112233u, counter);
    }

    [Fact]
    public void WhenTestVectorIsParsed_ThenItIsParsedWithItsCounter()
    {
        // Arrange
        using var aes = new AesCcm(VectorKey);

        // Act
        var status = BTHomeParser.TryParse(VectorServiceData, VectorMacAddress, aes, out var packet);

        // Assert
        Assert.Equal(BTHomeParseStatus.Parsed, status);
        Assert.Equal(0x00112233u, packet.Counter);
        Assert.Equal((byte)0x41, packet.DeviceInformation);
        Assert.Empty(packet.ButtonEvents);
    }

    [Fact]
    public void WhenTestPacketBuilderEncryptsTheVector_ThenItMatchesThePublishedServiceData()
    {
        // Act
        var serviceData = BTHomeTestPackets.Encrypt(VectorKey, VectorMacAddress, 0x41, 0x00112233, Convert.FromHexString("02ca0903bf13"));

        // Assert
        Assert.Equal(VectorServiceData, serviceData);
    }

    [Fact]
    public void WhenKeyIsWrong_ThenDecryptionFails()
    {
        // Arrange
        var wrongKey = (byte[])VectorKey.Clone();
        wrongKey[0] ^= 0xFF;
        using var aes = new AesCcm(wrongKey);

        // Act
        var status = BTHomeParser.TryParse(VectorServiceData, VectorMacAddress, aes, out _);

        // Assert
        Assert.Equal(BTHomeParseStatus.DecryptionFailed, status);
    }

    [Fact]
    public void WhenEncryptedPacketArrivesWithoutKey_ThenItIsEncryptedWithoutKey()
    {
        // Act
        var status = BTHomeParser.TryParse(VectorServiceData, VectorMacAddress, null, out _);

        // Assert
        Assert.Equal(BTHomeParseStatus.EncryptedWithoutKey, status);
    }

    [Fact]
    public void WhenEncryptedButtonPacketIsParsed_ThenItsButtonEventAndBatteryAreRead()
    {
        // Arrange
        using var aes = new AesCcm(VectorKey);
        var serviceData = BTHomeTestPackets.Encrypt(VectorKey, VectorMacAddress, BTHomeTestPackets.Encrypted, 42, [0x00, 0x09, 0x01, 0x5A, 0x3A, 0x02]);

        // Act
        var status = BTHomeParser.TryParse(serviceData, VectorMacAddress, aes, out var packet);

        // Assert
        Assert.Equal(BTHomeParseStatus.Parsed, status);
        Assert.Equal(42u, packet.Counter);
        Assert.Equal((byte)9, packet.PacketId);
        Assert.Equal((byte)90, packet.BatteryPercent);
        Assert.Equal(new byte[] { 0x02 }, packet.ButtonEvents);
    }
}
