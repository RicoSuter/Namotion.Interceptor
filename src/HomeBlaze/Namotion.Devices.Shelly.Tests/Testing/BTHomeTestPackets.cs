using System.Buffers.Binary;
using Namotion.Devices.Shelly.Bluetooth.BTHome;

namespace Namotion.Devices.Shelly.Tests.Testing;

/// <summary>
/// Builds BTHome v2 service data like a BLU device sends it.
/// </summary>
internal static class BTHomeTestPackets
{
    /// <summary>The device information byte of an unencrypted, trigger-based BTHome v2 device such as a BLU button.</summary>
    public const byte Unencrypted = 0x44;

    /// <summary>The device information byte of an encrypted, trigger-based BTHome v2 device.</summary>
    public const byte Encrypted = 0x45;

    /// <summary>Returns the device information byte, the packet id object and the given objects.</summary>
    public static byte[] Plain(byte packetId, params byte[] objects) => [Unencrypted, 0x00, packetId, .. objects];

    /// <summary>Encrypts the objects: device information byte, ciphertext, counter (little-endian) and a 4-byte tag.</summary>
    public static byte[] Encrypt(byte[] key, byte[] macAddress, byte deviceInformation, uint counter, byte[] objects)
    {
        var counterBytes = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(counterBytes, counter);

        var nonce = new byte[13];
        macAddress.CopyTo(nonce, 0);
        nonce[6] = 0xD2;
        nonce[7] = 0xFC;
        nonce[8] = deviceInformation;
        counterBytes.CopyTo(nonce, 9);

        var ciphertext = new byte[objects.Length];
        var tag = new byte[4];
        using var cipher = new AesCcmCipher(key);
        cipher.Encrypt(nonce, objects, ciphertext, tag);

        return [deviceInformation, .. ciphertext, .. counterBytes, .. tag];
    }
}
