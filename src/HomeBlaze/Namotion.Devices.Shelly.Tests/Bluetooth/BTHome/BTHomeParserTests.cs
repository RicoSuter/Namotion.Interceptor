using Namotion.Devices.Shelly.Bluetooth.BTHome;
using Namotion.Devices.Shelly.Tests.Testing;
using Xunit;

namespace Namotion.Devices.Shelly.Tests.Bluetooth.BTHome;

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
        using var aes = new AesCcmCipher(VectorKey);

        // Act
        var status = BTHomeParser.TryParse(Convert.FromHexString("4100010203040506"), VectorMacAddress, aes, out _);

        // Assert
        Assert.Equal(BTHomeParseStatus.Truncated, status);
    }

    [Fact]
    public void WhenTestVectorIsDecrypted_ThenItsObjectsAndCounterAreRead()
    {
        // Arrange
        using var aes = new AesCcmCipher(VectorKey);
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
        using var aes = new AesCcmCipher(VectorKey);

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
        using var aes = new AesCcmCipher(wrongKey);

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
        using var aes = new AesCcmCipher(VectorKey);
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

    // The fixed object sizes of https://bthome.io/format/, listed independently of the parser's table.
    // The button object 0x3A is left out, it is the marker the test reads.
    private static readonly (int Id, int Size)[] ObjectSizes =
    [
        (0x00, 1), (0x01, 1), (0x02, 2), (0x03, 2), (0x04, 3), (0x05, 3), (0x06, 2), (0x07, 2),
        (0x08, 2), (0x09, 1), (0x0A, 3), (0x0B, 3), (0x0C, 2), (0x0D, 2), (0x0E, 2), (0x0F, 1),
        (0x10, 1), (0x11, 1), (0x12, 2), (0x13, 2), (0x14, 2), (0x15, 1), (0x16, 1), (0x17, 1),
        (0x18, 1), (0x19, 1), (0x1A, 1), (0x1B, 1), (0x1C, 1), (0x1D, 1), (0x1E, 1), (0x1F, 1),
        (0x20, 1), (0x21, 1), (0x22, 1), (0x23, 1), (0x24, 1), (0x25, 1), (0x26, 1), (0x27, 1),
        (0x28, 1), (0x29, 1), (0x2A, 1), (0x2B, 1), (0x2C, 1), (0x2D, 1), (0x2E, 1), (0x2F, 1),
        (0x3C, 2), (0x3D, 2), (0x3E, 4), (0x3F, 2),
        (0x40, 2), (0x41, 2), (0x42, 3), (0x43, 2), (0x44, 2), (0x45, 2), (0x46, 1), (0x47, 2),
        (0x48, 2), (0x49, 2), (0x4A, 2), (0x4B, 3), (0x4C, 4), (0x4D, 4), (0x4E, 4), (0x4F, 4),
        (0x50, 4), (0x51, 2), (0x52, 2), (0x55, 4), (0x56, 2), (0x57, 1), (0x58, 1), (0x59, 1),
        (0x5A, 2), (0x5B, 4), (0x5C, 4), (0x5D, 2), (0x5E, 2), (0x5F, 2),
        (0x60, 1), (0x61, 2), (0x62, 4), (0x63, 4), (0x64, 1), (0x65, 1), (0x66, 2), (0x67, 1),
        (0xF0, 2), (0xF1, 4), (0xF2, 3)
    ];

    public static IEnumerable<object[]> ObjectSizeData => ObjectSizes.Select(entry => new object[] { entry.Id, entry.Size });

    [Theory]
    [MemberData(nameof(ObjectSizeData))]
    public void WhenPacketHasObjectOfFixedSize_ThenItIsReadPastToTheButtonObject(int objectId, int size)
    {
        // Arrange
        byte[] serviceData = [BTHomeTestPackets.Unencrypted, (byte)objectId, .. Enumerable.Repeat((byte)0xFF, size), 0x3A, 0x01];

        // Act
        var status = BTHomeParser.TryParse(serviceData, default, null, out var packet);

        // Assert
        Assert.Equal(BTHomeParseStatus.Parsed, status);
        Assert.Equal(new byte[] { 0x01 }, packet.ButtonEvents);
    }

    [Fact]
    public void WhenEncryptedPacketHasNoCiphertext_ThenItParsesToAnEmptyPacket()
    {
        // Arrange
        using var aes = new AesCcmCipher(VectorKey);
        var serviceData = BTHomeTestPackets.Encrypt(VectorKey, VectorMacAddress, BTHomeTestPackets.Encrypted, 5, []);

        // Act
        var status = BTHomeParser.TryParse(serviceData, VectorMacAddress, aes, out var packet);

        // Assert
        Assert.Equal(9, serviceData.Length);
        Assert.Equal(BTHomeParseStatus.Parsed, status);
        Assert.Equal(5u, packet.Counter);
        Assert.Null(packet.PacketId);
        Assert.Empty(packet.ButtonEvents);
    }

    [Theory]
    [InlineData(BTHomeTestPackets.Unencrypted)]
    [InlineData(BTHomeTestPackets.Encrypted)]
    public void WhenServiceDataIsLongerThanBluetoothAllows_ThenItIsTooLong(byte deviceInformation)
    {
        // Arrange
        using var aes = new AesCcmCipher(VectorKey);
        var serviceData = new byte[256];
        serviceData[0] = deviceInformation;

        // Act
        var status = BTHomeParser.TryParse(serviceData, VectorMacAddress, aes, out var packet);

        // Assert
        Assert.Equal(BTHomeParseStatus.TooLong, status);
        Assert.Equal(default, packet);
    }

    [Fact]
    public void WhenServiceDataHasTheMaximumLength_ThenItIsParsed()
    {
        // Arrange
        var objects = Enumerable.Range(0, 127).SelectMany(index => new byte[] { 0x3A, (byte)index }).ToArray();

        // Act
        var status = BTHomeParser.TryParse([BTHomeTestPackets.Unencrypted, .. objects], default, null, out var packet);

        // Assert
        Assert.Equal(BTHomeParseStatus.Parsed, status);
        Assert.Equal(127, packet.ButtonEvents.Length);
    }

    [Fact]
    public void WhenUnencryptedPayloadIsLongerThanTheStackLimit_ThenAllButtonEventsAreRead()
    {
        // Arrange
        byte[] objects = [.. Enumerable.Range(0, 50).SelectMany(index => new byte[] { 0x3A, (byte)index })];

        // Act
        var status = BTHomeParser.TryParse([BTHomeTestPackets.Unencrypted, .. objects], default, null, out var packet);

        // Assert
        Assert.Equal(BTHomeParseStatus.Parsed, status);
        Assert.Equal(Enumerable.Range(0, 50).Select(index => (byte)index), packet.ButtonEvents);
    }

    [Fact]
    public void WhenEncryptedPayloadIsLongerThanTheStackLimit_ThenAllButtonEventsAreRead()
    {
        // Arrange
        using var aes = new AesCcmCipher(VectorKey);
        var objects = Enumerable.Range(0, 50).SelectMany(index => new byte[] { 0x3A, (byte)index }).ToArray();
        var serviceData = BTHomeTestPackets.Encrypt(VectorKey, VectorMacAddress, BTHomeTestPackets.Encrypted, 7, objects);

        // Act
        var status = BTHomeParser.TryParse(serviceData, VectorMacAddress, aes, out var packet);

        // Assert
        Assert.Equal(BTHomeParseStatus.Parsed, status);
        Assert.Equal(Enumerable.Range(0, 50).Select(index => (byte)index), packet.ButtonEvents);
    }

    [Theory]
    [InlineData("4400013A01", true)]
    [InlineData("4002CA093A01", true)]
    [InlineData("4053023A3A3A01", true)]
    [InlineData("440001016402CA09", false)]
    [InlineData("4053023A3A", false)]
    [InlineData("40FF3A01", false)]
    [InlineData("403A", false)]
    [InlineData("4511223344556677889900AABB", false)]
    [InlineData("203A01", false)]
    [InlineData("", false)]
    public void WhenCheckingForAButtonObject_ThenOnlyAnUnencryptedVersion2ObjectCounts(string serviceDataHex, bool expected)
    {
        // Act
        var containsButton = BTHomeParser.ContainsButtonObject(Convert.FromHexString(serviceDataHex));

        // Assert
        Assert.Equal(expected, containsButton);
    }

    [Theory]
    [InlineData("4511223344556677889900AABB", true)]
    [InlineData("41", true)]
    [InlineData("4400013A01", false)]
    [InlineData("2111223344556677889900AABB", false)]
    [InlineData("", false)]
    public void WhenCheckingForEncryption_ThenOnlyAVersion2PacketWithTheFlagCounts(string serviceDataHex, bool expected)
    {
        // Act
        var isEncrypted = BTHomeParser.IsEncrypted(Convert.FromHexString(serviceDataHex));

        // Assert
        Assert.Equal(expected, isEncrypted);
    }
}
