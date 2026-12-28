using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Namotion.Devices.Shelly.Bluetooth.BTHome;

// Built on the AES block cipher alone instead of System.Security.Cryptography.AesCcm, which macOS does not support.

/// <summary>
/// AES-CCM (RFC 3610, NIST SP 800-38C) with a 13-byte nonce (a length field of L = 2 bytes, so a payload of at most
/// 65535 bytes) and a tag of 4 to 16 bytes in steps of two.
/// </summary>
/// <remarks>
/// An instance is used by one caller at a time: the underlying <see cref="Aes"/> is not documented as thread-safe.
/// </remarks>
internal sealed class AesCcmCipher : IDisposable
{
    /// <summary>The length of a nonce in bytes.</summary>
    public const int NonceLength = 13;

    private const int BlockLength = 16;
    private const int LengthFieldLength = BlockLength - 1 - NonceLength;
    private const int MaximumPayloadLength = ushort.MaxValue;

    // Associated data from 0xFF00 bytes on needs a longer length encoding, which nothing here needs.
    private const int MaximumAssociatedDataLength = 0xFEFF;

    // How many blocks one call of the block cipher processes; bounds the stack use to a few hundred bytes.
    private const int BlocksPerCall = 8;
    private const int BufferLength = BlocksPerCall * BlockLength;

    private readonly Aes _aes;

    /// <summary>Initializes a new instance with a key of 16, 24 or 32 bytes.</summary>
    /// <param name="key">The key; copied, so the caller may clear it afterwards.</param>
    public AesCcmCipher(ReadOnlySpan<byte> key)
    {
        _aes = Aes.Create();
        try
        {
            _aes.SetKey(key);
        }
        catch
        {
            _aes.Dispose();
            throw;
        }
    }

    /// <summary>Decrypts and verifies a payload.</summary>
    /// <param name="nonce">The nonce, <see cref="NonceLength"/> bytes.</param>
    /// <param name="ciphertext">The ciphertext.</param>
    /// <param name="tag">The tag, 4 to 16 bytes in steps of two.</param>
    /// <param name="plaintext">Receives the plaintext; as long as <paramref name="ciphertext"/> and not overlapping it, unless it is the same memory.</param>
    /// <param name="associatedData">The associated data that the tag also authenticates.</param>
    /// <returns>False when the tag does not match; <paramref name="plaintext"/> is then cleared.</returns>
    public bool TryDecrypt(ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> ciphertext, ReadOnlySpan<byte> tag, Span<byte> plaintext, ReadOnlySpan<byte> associatedData = default)
    {
        Validate(nonce, ciphertext.Length, plaintext.Length, tag.Length, associatedData.Length);

        Span<byte> firstKeyBlock = stackalloc byte[BlockLength];
        Span<byte> expectedTag = stackalloc byte[BlockLength];
        try
        {
            ApplyKeyStream(nonce, ciphertext, plaintext, firstKeyBlock);
            ComputeMac(nonce, associatedData, plaintext, tag.Length, expectedTag);
            Xor(expectedTag, firstKeyBlock);

            if (CryptographicOperations.FixedTimeEquals(expectedTag[..tag.Length], tag))
                return true;

            CryptographicOperations.ZeroMemory(plaintext);
            return false;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(firstKeyBlock);
            CryptographicOperations.ZeroMemory(expectedTag);
        }
    }

    /// <summary>Encrypts a payload and computes its tag.</summary>
    /// <param name="nonce">The nonce, <see cref="NonceLength"/> bytes.</param>
    /// <param name="plaintext">The plaintext.</param>
    /// <param name="ciphertext">Receives the ciphertext; as long as <paramref name="plaintext"/> and not overlapping it.</param>
    /// <param name="tag">Receives the tag; 4 to 16 bytes in steps of two.</param>
    /// <param name="associatedData">The associated data that the tag also authenticates.</param>
    public void Encrypt(ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> plaintext, Span<byte> ciphertext, Span<byte> tag, ReadOnlySpan<byte> associatedData = default)
    {
        Validate(nonce, plaintext.Length, ciphertext.Length, tag.Length, associatedData.Length);

        Span<byte> mac = stackalloc byte[BlockLength];
        Span<byte> firstKeyBlock = stackalloc byte[BlockLength];
        try
        {
            ComputeMac(nonce, associatedData, plaintext, tag.Length, mac);
            ApplyKeyStream(nonce, plaintext, ciphertext, firstKeyBlock);
            Xor(mac, firstKeyBlock);
            mac[..tag.Length].CopyTo(tag);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(mac);
            CryptographicOperations.ZeroMemory(firstKeyBlock);
        }
    }

    /// <inheritdoc />
    public void Dispose() => _aes.Dispose();

    private static void Validate(ReadOnlySpan<byte> nonce, int inputLength, int outputLength, int tagLength, int associatedDataLength)
    {
        if (nonce.Length != NonceLength)
            throw new ArgumentException($"The nonce must be {NonceLength} bytes.", nameof(nonce));

        if (tagLength is < 4 or > BlockLength || tagLength % 2 != 0)
            throw new ArgumentException("The tag must be 4 to 16 bytes in steps of two.", "tag");

        if (inputLength != outputLength)
            throw new ArgumentException("The output must be as long as the input.");

        if (inputLength > MaximumPayloadLength)
            throw new ArgumentException($"The payload must be at most {MaximumPayloadLength} bytes.");

        if (associatedDataLength > MaximumAssociatedDataLength)
            throw new ArgumentException($"The associated data must be at most {MaximumAssociatedDataLength} bytes.", "associatedData");
    }

    // Writes the CBC-MAC T of B0, the encoded associated data and the plaintext, each padded to a block, to mac.
    private void ComputeMac(ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> associatedData, ReadOnlySpan<byte> plaintext, int tagLength, Span<byte> mac)
    {
        // buffer holds plaintext and output the CBC chain, so both are cleared before returning.
        Span<byte> buffer = stackalloc byte[BufferLength];
        Span<byte> output = stackalloc byte[BufferLength];
        try
        {
            WriteMacInput(new CbcMacWriter(_aes, buffer, output, mac), nonce, associatedData, plaintext, tagLength);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(buffer);
            CryptographicOperations.ZeroMemory(output);
        }
    }

    private static void WriteMacInput(CbcMacWriter writer, ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> associatedData, ReadOnlySpan<byte> plaintext, int tagLength)
    {
        Span<byte> header = stackalloc byte[BlockLength];
        header[0] = (byte)((associatedData.IsEmpty ? 0 : 0x40) | (((tagLength - 2) / 2) << 3) | (LengthFieldLength - 1));
        nonce.CopyTo(header[1..]);
        BinaryPrimitives.WriteUInt16BigEndian(header[(1 + NonceLength)..], (ushort)plaintext.Length);
        writer.Append(header);

        if (!associatedData.IsEmpty)
        {
            BinaryPrimitives.WriteUInt16BigEndian(header, (ushort)associatedData.Length);
            writer.Append(header[..2]);
            writer.Append(associatedData);
            writer.PadToBlock();
        }

        writer.Append(plaintext);
        writer.PadToBlock();
        writer.Flush();
    }

    // XORs input with the key stream S1, S2, ... into output and writes S0, which encrypts the tag, to firstKeyBlock.
    private void ApplyKeyStream(ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> input, Span<byte> output, Span<byte> firstKeyBlock)
    {
        Span<byte> counters = stackalloc byte[BufferLength];
        Span<byte> keyStream = stackalloc byte[BufferLength];
        try
        {
            ApplyKeyStream(nonce, input, output, firstKeyBlock, counters, keyStream);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(counters);
            CryptographicOperations.ZeroMemory(keyStream);
        }
    }

    private void ApplyKeyStream(
        ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> input, Span<byte> output, Span<byte> firstKeyBlock, Span<byte> counters, Span<byte> keyStream)
    {
        var blockCount = 1 + (input.Length + BlockLength - 1) / BlockLength;
        var offset = 0;
        for (var firstBlock = 0; firstBlock < blockCount; firstBlock += BlocksPerCall)
        {
            var blocks = Math.Min(BlocksPerCall, blockCount - firstBlock);
            for (var block = 0; block < blocks; block++)
            {
                var counter = counters.Slice(block * BlockLength, BlockLength);
                counter[0] = LengthFieldLength - 1;
                nonce.CopyTo(counter[1..]);
                BinaryPrimitives.WriteUInt16BigEndian(counter[(1 + NonceLength)..], (ushort)(firstBlock + block));
            }

            var length = blocks * BlockLength;
            _aes.EncryptEcb(counters[..length], keyStream, PaddingMode.None);

            var stream = keyStream[..length];
            if (firstBlock == 0)
            {
                stream[..BlockLength].CopyTo(firstKeyBlock);
                stream = stream[BlockLength..];
            }

            var count = Math.Min(stream.Length, input.Length - offset);
            for (var index = 0; index < count; index++)
                output[offset + index] = (byte)(input[offset + index] ^ stream[index]);

            offset += count;
        }
    }

    private static void Xor(Span<byte> target, ReadOnlySpan<byte> other)
    {
        for (var index = 0; index < target.Length; index++)
            target[index] ^= other[index];
    }

    /// <summary>
    /// Collects the blocks of a CBC-MAC and encrypts them in CBC mode a buffer at a time, chaining through the last
    /// output block, which is the MAC once everything is flushed.
    /// </summary>
    private ref struct CbcMacWriter
    {
        private readonly Aes _aes;
        private readonly Span<byte> _buffer;
        private readonly Span<byte> _output;
        private readonly Span<byte> _mac;
        private int _count;

        // mac starts as the zero IV and holds the chaining value between flushes.
        public CbcMacWriter(Aes aes, Span<byte> buffer, Span<byte> output, Span<byte> mac)
        {
            _aes = aes;
            _buffer = buffer;
            _output = output;
            _mac = mac;
            _count = 0;
            _mac.Clear();
        }

        public void Append(scoped ReadOnlySpan<byte> data)
        {
            while (!data.IsEmpty)
            {
                var length = Math.Min(data.Length, _buffer.Length - _count);
                data[..length].CopyTo(_buffer[_count..]);
                _count += length;
                data = data[length..];
                if (_count == _buffer.Length)
                    Flush();
            }
        }

        public void PadToBlock()
        {
            var padding = (BlockLength - _count % BlockLength) % BlockLength;
            _buffer.Slice(_count, padding).Clear();
            _count += padding;
            if (_count == _buffer.Length)
                Flush();
        }

        // Expects whole blocks.
        public void Flush()
        {
            if (_count == 0)
                return;

            _aes.EncryptCbc(_buffer[.._count], _mac, _output, PaddingMode.None);
            _output.Slice(_count - BlockLength, BlockLength).CopyTo(_mac);
            _count = 0;
        }
    }
}
