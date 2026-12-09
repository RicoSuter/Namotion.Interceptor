using System.Security.Cryptography;
using Xunit;
using Namotion.Devices.Shelly.Bluetooth.BTHome;

namespace Namotion.Devices.Shelly.Tests.Bluetooth.BTHome;

public class AesCcmCipherTests
{
    private const string RfcKey = "C0C1C2C3C4C5C6C7C8C9CACBCCCDCECF";
    private const string LongVectorNonce = "00000003020100A0A1A2A3A4A5";

    // The encryption test vector of https://bthome.io/encryption/.
    private static readonly byte[] BTHomeKey = Convert.FromHexString("231d39c1d7cc1ab1aee224cd096db932");
    private static readonly byte[] BTHomeNonce = Convert.FromHexString("5448e68f80a5d2fc4133221100");
    private static readonly byte[] BTHomeCiphertext = Convert.FromHexString("e445f3c9962b");
    private static readonly byte[] BTHomeTag = Convert.FromHexString("6c7c4519");
    private static readonly byte[] BTHomePlaintext = Convert.FromHexString("02ca0903bf13");

    // Packet vectors #1 to #4 (M = 8) and #7 (M = 10) of RFC 3610 section 8: key, nonce, associated data (the cleartext
    // header), plaintext, ciphertext and tag (the authenticated and encrypted output after the header).
    public static TheoryData<string, string, string, string, string, string> RfcVectors => new()
    {
        {
            RfcKey, "00000003020100A0A1A2A3A4A5", "0001020304050607",
            "08090A0B0C0D0E0F101112131415161718191A1B1C1D1E",
            "588C979A61C663D2F066D0C2C0F989806D5F6B61DAC384", "17E8D12CFDF926E0"
        },
        {
            RfcKey, "00000004030201A0A1A2A3A4A5", "0001020304050607",
            "08090A0B0C0D0E0F101112131415161718191A1B1C1D1E1F",
            "72C91A36E135F8CF291CA894085C87E3CC15C439C9E43A3B", "A091D56E10400916"
        },
        {
            RfcKey, "00000005040302A0A1A2A3A4A5", "0001020304050607",
            "08090A0B0C0D0E0F101112131415161718191A1B1C1D1E1F20",
            "51B1E5F44A197D1DA46B0F8E2D282AE871E838BB64DA859657", "4ADAA76FBD9FB0C5"
        },
        {
            RfcKey, "00000006050403A0A1A2A3A4A5", "000102030405060708090A0B",
            "0C0D0E0F101112131415161718191A1B1C1D1E",
            "A28C6865939A9A79FAAA5C4C2A9D4A91CDAC8C", "96C861B9C9E61EF1"
        },
        {
            RfcKey, "00000009080706A0A1A2A3A4A5", "0001020304050607",
            "08090A0B0C0D0E0F101112131415161718191A1B1C1D1E",
            "0135D1B2C95F41D5D1D4FEC185D166B8094E999DFED96C", "048C56602C97ACBB7490"
        }
    };

    // Vectors longer than the internal buffers, generated with Python's cryptography package (AESCCM) for the RFC 3610
    // key and the nonce of packet vector #1: associated data byte i is 255 - i and plaintext byte i is i (both modulo 256).
    public static TheoryData<int, int, string, string> LongVectors => new()
    {
        {
            300, 262,
            "50849F9269CE6BDAE87EC8DAD8E1919865576369D2CB8CE87C15861DC27013903E03B709C81A4DAC9A873874DBCEB6435C85D8B96124E456EDDD1330BBBEB0E6CF9A90952E75221813C9B7AB34E097F6D035ACA8A82E541ACBF72DB931455CACF987C51006094E406D245765259DD6E22EC5FAA559D8FC57A1A25AFAF9134E5542F28FD9182571E854E5E604B6AF06053E1EA736F16F779F1951462D5B3F14FFBCA00C381266A5BC1995C9434F6F651821DFFB62B28F3971BD1490C18F877E50CBC2B4D90BF57CBD40B3854B0448D3220CC8D8CF1F0B482F96093798AD2017AA0ADF74D98F53B5348875C7040B619997C49D75B76DD2FF5F078F49A211EB23D7EFB340D9304F",
            "D39AFD9B"
        },
        {
            0, 128,
            "50849F9269CE6BDAE87EC8DAD8E1919865576369D2CB8CE87C15861DC27013903E03B709C81A4DAC9A873874DBCEB6435C85D8B96124E456EDDD1330BBBEB0E6CF9A90952E75221813C9B7AB34E097F6D035ACA8A82E541ACBF72DB931455CACF987C51006094E406D245765259DD6E22EC5FAA559D8FC57A1A25AFAF9134E55",
            "80846497"
        },
        {
            0, 240,
            "50849F9269CE6BDAE87EC8DAD8E1919865576369D2CB8CE87C15861DC27013903E03B709C81A4DAC9A873874DBCEB6435C85D8B96124E456EDDD1330BBBEB0E6CF9A90952E75221813C9B7AB34E097F6D035ACA8A82E541ACBF72DB931455CACF987C51006094E406D245765259DD6E22EC5FAA559D8FC57A1A25AFAF9134E5542F28FD9182571E854E5E604B6AF06053E1EA736F16F779F1951462D5B3F14FFBCA00C381266A5BC1995C9434F6F651821DFFB62B28F3971BD1490C18F877E50CBC2B4D90BF57CBD40B3854B0448D3220CC8D8CF1F0B482F96093798AD2017AA0ADF74D98F53B5348875C7040B619997",
            "609E5C0123F21D6DF6578E308AF3D6EA"
        }
    };

    [Theory]
    [MemberData(nameof(LongVectors))]
    public void WhenLongVectorIsDecrypted_ThenThePlaintextIsReturned(int associatedDataLength, int payloadLength, string ciphertext, string tag)
    {
        // Arrange
        using var cipher = new AesCcmCipher(Convert.FromHexString(RfcKey));
        var plaintext = new byte[payloadLength];

        // Act
        var isDecrypted = cipher.TryDecrypt(
            Convert.FromHexString(LongVectorNonce), Convert.FromHexString(ciphertext), Convert.FromHexString(tag), plaintext,
            CreateLongVectorAssociatedData(associatedDataLength));

        // Assert
        Assert.True(isDecrypted);
        Assert.Equal(CreateLongVectorPlaintext(payloadLength), plaintext);
    }

    [Theory]
    [MemberData(nameof(LongVectors))]
    public void WhenLongVectorIsEncrypted_ThenTheCiphertextAndTagAreReturned(int associatedDataLength, int payloadLength, string ciphertext, string tag)
    {
        // Arrange
        using var cipher = new AesCcmCipher(Convert.FromHexString(RfcKey));
        var actualCiphertext = new byte[payloadLength];
        var actualTag = new byte[tag.Length / 2];

        // Act
        cipher.Encrypt(
            Convert.FromHexString(LongVectorNonce), CreateLongVectorPlaintext(payloadLength), actualCiphertext, actualTag,
            CreateLongVectorAssociatedData(associatedDataLength));

        // Assert
        Assert.Equal(Convert.FromHexString(ciphertext), actualCiphertext);
        Assert.Equal(Convert.FromHexString(tag), actualTag);
    }

    private static byte[] CreateLongVectorAssociatedData(int length) => [.. Enumerable.Range(0, length).Select(index => (byte)(255 - index))];

    private static byte[] CreateLongVectorPlaintext(int length) => [.. Enumerable.Range(0, length).Select(index => (byte)index)];

    [Theory]
    [MemberData(nameof(RfcVectors))]
    public void WhenRfcVectorIsDecrypted_ThenThePlaintextIsReturned(
        string key, string nonce, string associatedData, string plaintext, string ciphertext, string tag)
    {
        // Arrange
        using var cipher = new AesCcmCipher(Convert.FromHexString(key));
        var actual = new byte[plaintext.Length / 2];

        // Act
        var isDecrypted = cipher.TryDecrypt(
            Convert.FromHexString(nonce), Convert.FromHexString(ciphertext), Convert.FromHexString(tag), actual, Convert.FromHexString(associatedData));

        // Assert
        Assert.True(isDecrypted);
        Assert.Equal(Convert.FromHexString(plaintext), actual);
    }

    [Theory]
    [MemberData(nameof(RfcVectors))]
    public void WhenRfcVectorIsEncrypted_ThenTheCiphertextAndTagAreReturned(
        string key, string nonce, string associatedData, string plaintext, string ciphertext, string tag)
    {
        // Arrange
        using var cipher = new AesCcmCipher(Convert.FromHexString(key));
        var actualCiphertext = new byte[plaintext.Length / 2];
        var actualTag = new byte[tag.Length / 2];

        // Act
        cipher.Encrypt(
            Convert.FromHexString(nonce), Convert.FromHexString(plaintext), actualCiphertext, actualTag, Convert.FromHexString(associatedData));

        // Assert
        Assert.Equal(Convert.FromHexString(ciphertext), actualCiphertext);
        Assert.Equal(Convert.FromHexString(tag), actualTag);
    }

    [Fact]
    public void WhenBTHomeVectorIsDecrypted_ThenThePlaintextIsReturned()
    {
        // Arrange
        using var cipher = new AesCcmCipher(BTHomeKey);
        var plaintext = new byte[BTHomeCiphertext.Length];

        // Act
        var isDecrypted = cipher.TryDecrypt(BTHomeNonce, BTHomeCiphertext, BTHomeTag, plaintext);

        // Assert
        Assert.True(isDecrypted);
        Assert.Equal(BTHomePlaintext, plaintext);
    }

    [Fact]
    public void WhenBTHomeVectorIsEncrypted_ThenTheCiphertextAndTagAreReturned()
    {
        // Arrange
        using var cipher = new AesCcmCipher(BTHomeKey);
        var ciphertext = new byte[BTHomePlaintext.Length];
        var tag = new byte[BTHomeTag.Length];

        // Act
        cipher.Encrypt(BTHomeNonce, BTHomePlaintext, ciphertext, tag);

        // Assert
        Assert.Equal(BTHomeCiphertext, ciphertext);
        Assert.Equal(BTHomeTag, tag);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    public void WhenACiphertextBitIsFlipped_ThenVerificationFailsAndThePlaintextIsCleared(int index)
    {
        // Arrange
        using var cipher = new AesCcmCipher(BTHomeKey);
        var ciphertext = (byte[])BTHomeCiphertext.Clone();
        ciphertext[index] ^= 0x01;
        var plaintext = Enumerable.Repeat((byte)0xAA, ciphertext.Length).ToArray();

        // Act
        var isDecrypted = cipher.TryDecrypt(BTHomeNonce, ciphertext, BTHomeTag, plaintext);

        // Assert
        Assert.False(isDecrypted);
        Assert.All(plaintext, value => Assert.Equal(0, value));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public void WhenATagBitIsFlipped_ThenVerificationFailsAndThePlaintextIsCleared(int index)
    {
        // Arrange
        using var cipher = new AesCcmCipher(BTHomeKey);
        var tag = (byte[])BTHomeTag.Clone();
        tag[index] ^= 0x80;
        var plaintext = Enumerable.Repeat((byte)0xAA, BTHomeCiphertext.Length).ToArray();

        // Act
        var isDecrypted = cipher.TryDecrypt(BTHomeNonce, BTHomeCiphertext, tag, plaintext);

        // Assert
        Assert.False(isDecrypted);
        Assert.All(plaintext, value => Assert.Equal(0, value));
    }

    [Fact]
    public void WhenAnAssociatedDataBitIsFlipped_ThenVerificationFails()
    {
        // Arrange
        using var cipher = new AesCcmCipher(Convert.FromHexString(RfcKey));
        var plaintext = new byte[23];

        // Act
        var isDecrypted = cipher.TryDecrypt(
            Convert.FromHexString("00000003020100A0A1A2A3A4A5"),
            Convert.FromHexString("588C979A61C663D2F066D0C2C0F989806D5F6B61DAC384"),
            Convert.FromHexString("17E8D12CFDF926E0"),
            plaintext,
            Convert.FromHexString("0001020304050617"));

        // Assert
        Assert.False(isDecrypted);
    }

    [Fact]
    public void WhenThePayloadIsEmpty_ThenOnlyTheTagIsVerified()
    {
        // Arrange
        using var cipher = new AesCcmCipher(BTHomeKey);
        var tag = new byte[4];
        cipher.Encrypt(BTHomeNonce, [], [], tag);
        var wrongTag = (byte[])tag.Clone();
        wrongTag[0] ^= 0x01;

        // Act
        var isDecrypted = cipher.TryDecrypt(BTHomeNonce, [], tag, []);
        var isWrongTagDecrypted = cipher.TryDecrypt(BTHomeNonce, [], wrongTag, []);

        // Assert
        Assert.True(isDecrypted);
        Assert.False(isWrongTagDecrypted);
    }

    [Fact]
    public void WhenComparedWithThePlatformImplementation_ThenTheOutputsMatch()
    {
        // Only runs where the platform has AES-CCM (not macOS); it covers the payload, associated data and tag lengths
        // across several internal buffer sizes that the published vectors do not reach.
        if (!AesCcm.IsSupported)
            return;

        // Arrange
        var key = Convert.FromHexString(RfcKey);
        var nonce = Convert.FromHexString("00000003020100A0A1A2A3A4A5");
        using var platform = new AesCcm(key);
        using var cipher = new AesCcmCipher(key);
        var random = new Random(42);

        int[] payloadLengths = [.. Enumerable.Range(0, 41), 77, 112, 114, 128, 151, 188, 225, 240, 256, 262, 299];
        foreach (var associatedDataLength in new[] { 0, 1, 14, 15, 16, 110, 300 })
        {
            foreach (var tagLength in new[] { 4, 6, 8, 10, 12, 14, 16 })
            {
                foreach (var length in payloadLengths)
                {
                    var associatedData = new byte[associatedDataLength];
                    var plaintext = new byte[length];
                    random.NextBytes(associatedData);
                    random.NextBytes(plaintext);

                    var expectedCiphertext = new byte[length];
                    var expectedTag = new byte[tagLength];
                    platform.Encrypt(nonce, plaintext, expectedCiphertext, expectedTag, associatedData);

                    // Act
                    var ciphertext = new byte[length];
                    var tag = new byte[tagLength];
                    cipher.Encrypt(nonce, plaintext, ciphertext, tag, associatedData);
                    var decrypted = new byte[length];
                    var isDecrypted = cipher.TryDecrypt(nonce, expectedCiphertext, expectedTag, decrypted, associatedData);

                    // Assert
                    Assert.Equal(expectedCiphertext, ciphertext);
                    Assert.Equal(expectedTag, tag);
                    Assert.True(isDecrypted);
                    Assert.Equal(plaintext, decrypted);
                }
            }
        }
    }

    [Theory]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(18)]
    public void WhenTheTagLengthIsNotAllowed_ThenItThrows(int tagLength)
    {
        // Arrange
        using var cipher = new AesCcmCipher(BTHomeKey);

        // Act & Assert
        Assert.Throws<ArgumentException>(() => cipher.TryDecrypt(BTHomeNonce, BTHomeCiphertext, new byte[tagLength], new byte[BTHomeCiphertext.Length]));
    }

    [Fact]
    public void WhenTheNonceIsNotThirteenBytes_ThenItThrows()
    {
        // Arrange
        using var cipher = new AesCcmCipher(BTHomeKey);

        // Act & Assert
        Assert.Throws<ArgumentException>(() => cipher.TryDecrypt(new byte[12], BTHomeCiphertext, BTHomeTag, new byte[BTHomeCiphertext.Length]));
    }
}
