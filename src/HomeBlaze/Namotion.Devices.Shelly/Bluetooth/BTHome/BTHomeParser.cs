using System.Buffers.Binary;
using System.Security.Cryptography;
using Namotion.Devices.Shelly.Bluetooth;

namespace Namotion.Devices.Shelly.Bluetooth.BTHome;

/// <summary>
/// Reads BTHome v2 service data (https://bthome.io/format/): the data of a Bluetooth LE advertisement for the service
/// UUID 0xFCD2, device information byte first.
/// </summary>
internal static class BTHomeParser
{
    /// <summary>The length of an encryption key in bytes.</summary>
    public const int KeyLength = 16;

    /// <summary>The bit of the device information byte that marks an encrypted packet.</summary>
    public const byte EncryptionFlag = 0x01;

    /// <summary>The maximum length of Bluetooth LE service data in bytes.</summary>
    public const int MaximumServiceDataLength = 255;

    private const int SupportedVersion = 2;
    private const int CounterLength = 4;
    private const int TagLength = 4;
    private const int MaximumStackLength = 64;

    private const byte PacketIdObjectId = 0x00;
    private const byte BatteryObjectId = 0x01;
    private const byte ButtonObjectId = 0x3A;
    private const byte TextObjectId = 0x53;
    private const byte RawObjectId = 0x54;

    // The data length of each object id from 0x00 to 0x67, or 0 for an id without a fixed length (unused ids, command
    // 0x3B, text 0x53, raw 0x54), from https://bthome.io/format/.
    private static ReadOnlySpan<byte> FixedLengths =>
    [
        1, 1, 2, 2, 3, 3, 2, 2, 2, 1, 3, 3, 2, 2, 2, 1, // 0x00 to 0x0F
        1, 1, 2, 2, 2, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, // 0x10 to 0x1F
        1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, // 0x20 to 0x2F
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 2, 2, 4, 2, // 0x30 to 0x3F
        2, 2, 3, 2, 2, 2, 1, 2, 2, 2, 2, 3, 4, 4, 4, 4, // 0x40 to 0x4F
        4, 2, 2, 0, 0, 4, 2, 1, 1, 1, 2, 4, 4, 2, 2, 2, // 0x50 to 0x5F
        1, 2, 4, 4, 1, 1, 2, 1                          // 0x60 to 0x67
    ];

    /// <summary>Gets the BTHome version from bits 5 to 7 of the device information byte.</summary>
    public static int GetVersion(byte deviceInformation) => deviceInformation >> 5;

    /// <summary>
    /// Parses service data, decrypting it with <paramref name="aes"/> when its encryption flag is set.
    /// </summary>
    /// <param name="serviceData">The service data, device information byte first.</param>
    /// <param name="macAddress">The six bytes of the sender's MAC address in the order of its text form; only read for an encrypted packet.</param>
    /// <param name="aes">The AES-CCM cipher of the key, or null without a key.</param>
    /// <param name="packet">The packet when the result is <see cref="BTHomeParseStatus.Parsed"/>.</param>
    public static BTHomeParseStatus TryParse(ReadOnlySpan<byte> serviceData, ReadOnlySpan<byte> macAddress, AesCcmCipher? aes, out BTHomePacket packet)
    {
        packet = default;
        if (serviceData.IsEmpty)
            return BTHomeParseStatus.Truncated;

        if (serviceData.Length > MaximumServiceDataLength)
            return BTHomeParseStatus.TooLong;

        var deviceInformation = serviceData[0];
        if (GetVersion(deviceInformation) != SupportedVersion)
            return BTHomeParseStatus.UnsupportedVersion;

        if ((deviceInformation & EncryptionFlag) == 0)
        {
            packet = ParseObjects(deviceInformation, serviceData[1..], counter: null);
            return BTHomeParseStatus.Parsed;
        }

        if (serviceData.Length < 1 + CounterLength + TagLength)
            return BTHomeParseStatus.Truncated;

        if (aes is null)
            return BTHomeParseStatus.EncryptedWithoutKey;

        var plaintextLength = serviceData.Length - 1 - CounterLength - TagLength;
        Span<byte> plaintext = plaintextLength <= MaximumStackLength ? stackalloc byte[plaintextLength] : new byte[plaintextLength];
        if (!TryDecrypt(serviceData, macAddress, aes, plaintext, out var counter))
            return BTHomeParseStatus.DecryptionFailed;

        packet = ParseObjects(deviceInformation, plaintext, counter);
        CryptographicOperations.ZeroMemory(plaintext);
        return BTHomeParseStatus.Parsed;
    }

    /// <summary>
    /// Decrypts an encrypted packet: device information byte, ciphertext, counter (4 bytes, little-endian), tag (4 bytes).
    /// The nonce is the MAC address, the service UUID (<c>D2 FC</c>), the device information byte and the counter.
    /// </summary>
    /// <param name="serviceData">The service data, at least 9 bytes.</param>
    /// <param name="macAddress">The six bytes of the sender's MAC address in the order of its text form.</param>
    /// <param name="aes">The AES-CCM cipher of the key.</param>
    /// <param name="plaintext">Receives the objects; as long as the ciphertext.</param>
    /// <param name="counter">The counter of the packet.</param>
    /// <returns>False when the tag does not match.</returns>
    internal static bool TryDecrypt(ReadOnlySpan<byte> serviceData, ReadOnlySpan<byte> macAddress, AesCcmCipher aes, Span<byte> plaintext, out uint counter)
    {
        if (macAddress.Length != ShellyBluetoothAddress.ByteLength)
            throw new ArgumentException("A MAC address has six bytes.", nameof(macAddress));

        var counterBytes = serviceData.Slice(serviceData.Length - TagLength - CounterLength, CounterLength);
        counter = BinaryPrimitives.ReadUInt32LittleEndian(counterBytes);

        Span<byte> nonce = stackalloc byte[AesCcmCipher.NonceLength];
        macAddress.CopyTo(nonce);
        nonce[6] = 0xD2;
        nonce[7] = 0xFC;
        nonce[8] = serviceData[0];
        counterBytes.CopyTo(nonce[9..]);

        return aes.TryDecrypt(nonce, serviceData[1..^(CounterLength + TagLength)], serviceData[^TagLength..], plaintext);
    }

    /// <summary>Gets whether service data is BTHome v2 with the encryption flag set.</summary>
    /// <param name="serviceData">The service data, device information byte first.</param>
    public static bool IsEncrypted(ReadOnlySpan<byte> serviceData) =>
        !serviceData.IsEmpty && GetVersion(serviceData[0]) == SupportedVersion && (serviceData[0] & EncryptionFlag) != 0;

    /// <summary>
    /// Gets whether unencrypted BTHome v2 service data has a button object, without allocating. Encrypted data, another
    /// version and a button object after an unknown or truncated object count as none.
    /// </summary>
    /// <param name="serviceData">The service data, device information byte first.</param>
    public static bool ContainsButtonObject(ReadOnlySpan<byte> serviceData)
    {
        if (serviceData.IsEmpty || GetVersion(serviceData[0]) != SupportedVersion || (serviceData[0] & EncryptionFlag) != 0)
            return false;

        var objects = serviceData[1..];
        var offset = 0;
        while (TryReadObject(objects, ref offset, out var objectId, out _))
        {
            if (objectId == ButtonObjectId)
                return true;
        }

        return false;
    }

    private static BTHomePacket ParseObjects(byte deviceInformation, ReadOnlySpan<byte> objects, uint? counter)
    {
        byte? packetId = null;
        byte? batteryPercent = null;
        Span<byte> buttonEvents = objects.Length <= MaximumStackLength ? stackalloc byte[objects.Length] : new byte[objects.Length];
        var buttonEventCount = 0;

        var offset = 0;
        while (TryReadObject(objects, ref offset, out var objectId, out var dataOffset))
        {
            switch (objectId)
            {
                case PacketIdObjectId:
                    packetId = objects[dataOffset];
                    break;
                case BatteryObjectId:
                    batteryPercent = objects[dataOffset];
                    break;
                case ButtonObjectId:
                    buttonEvents[buttonEventCount++] = objects[dataOffset];
                    break;
            }
        }

        return new BTHomePacket(
            deviceInformation,
            packetId,
            counter,
            batteryPercent,
            buttonEventCount == 0 ? [] : buttonEvents[..buttonEventCount].ToArray());
    }

    /// <summary>
    /// Reads the object at <paramref name="offset"/> and moves the offset past it.
    /// </summary>
    /// <returns>False at the end, or at an unknown or truncated object, whose length is unknown, so nothing after it can be read.</returns>
    private static bool TryReadObject(ReadOnlySpan<byte> objects, ref int offset, out byte objectId, out int dataOffset)
    {
        objectId = 0;
        dataOffset = 0;
        if (offset >= objects.Length)
            return false;

        var id = objects[offset];
        var position = offset + 1;
        int length;
        if (id is TextObjectId or RawObjectId)
        {
            if (position >= objects.Length)
                return false;

            length = 1 + objects[position];
        }
        else if (!TryGetFixedLength(id, out length))
        {
            return false;
        }

        if (position + length > objects.Length)
            return false;

        objectId = id;
        dataOffset = position;
        offset = position + length;
        return true;
    }

    private static bool TryGetFixedLength(byte objectId, out int length)
    {
        length = objectId < FixedLengths.Length
            ? FixedLengths[objectId]
            : objectId switch
            {
                0xF0 => 2,
                0xF1 => 4,
                0xF2 => 3,
                _ => 0
            };
        return length > 0;
    }
}
