using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace Namotion.Devices.UniFi.Discovery;

/// <summary>
/// A reply of a UniFi device to the discovery request sent to UDP port 10001.
/// </summary>
/// <param name="MacAddress">The MAC address in upper case with colons.</param>
/// <param name="Name">The host name, or null when the reply carries none.</param>
/// <remarks>
/// Any host can answer, so each text is read without control and format characters, trimmed and cut to
/// <see cref="MaximumTextLength"/> characters.
/// </remarks>
/// <param name="Model">The short model, such as <c>UCGF</c>, or null.</param>
/// <param name="NetworkVersion">The version of the Network application, which only a console reports, or null.</param>
internal sealed record UniFiDiscoveryReply(string MacAddress, string? Name, string? Model, string? NetworkVersion)
{
    private const int HeaderLength = 4;
    private const int TlvHeaderLength = 3;
    private const int MacAddressLength = 6;
    private const byte MacAddressType = 0x01;
    private const byte NameType = 0x0B;
    private const byte ModelType = 0x0C;
    private const byte NetworkVersionType = 0x16;
    private const string HexDigits = "0123456789ABCDEF";
    internal const int MaximumTextLength = 64;

    /// <summary>
    /// Reads a reply from one datagram: version 1, command 0, the big-endian length of the rest, then entries of a type
    /// byte, a big-endian length (2 bytes) and the value.
    /// </summary>
    /// <returns>The reply, or null when the datagram is truncated, malformed or carries no MAC address.</returns>
    internal static UniFiDiscoveryReply? TryParse(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < HeaderLength || payload[0] != 1 || payload[1] != 0)
        {
            return null;
        }

        var length = BinaryPrimitives.ReadUInt16BigEndian(payload.Slice(2, 2));
        if (payload.Length - HeaderLength < length)
        {
            return null;
        }

        var entries = payload.Slice(HeaderLength, length);
        var fields = new Fields();
        while (TryReadEntry(ref entries, out var type, out var value))
        {
            fields.Read(type, value);
        }

        // Entries that remain are truncated.
        return entries.Length > 0 || fields.MacAddress is null
            ? null
            : new UniFiDiscoveryReply(fields.MacAddress, fields.Name, fields.Model, fields.NetworkVersion);
    }

    private struct Fields
    {
        public string? MacAddress, Name, Model, NetworkVersion;

        public void Read(byte type, ReadOnlySpan<byte> value)
        {
            switch (type)
            {
                case MacAddressType when value.Length == MacAddressLength:
                    MacAddress = FormatMacAddress(value);
                    break;
                case NameType:
                    Name = ReadText(value);
                    break;
                case ModelType:
                    Model = ReadText(value);
                    break;
                case NetworkVersionType:
                    NetworkVersion = ReadText(value);
                    break;
            }
        }

        private static string? ReadText(ReadOnlySpan<byte> value)
        {
            var decoded = Encoding.UTF8.GetString(value);
            var builder = new StringBuilder(Math.Min(decoded.Length, MaximumTextLength));
            foreach (var character in decoded)
            {
                if (!char.IsControl(character) && CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.Format)
                {
                    builder.Append(character);
                }
            }

            var text = builder.ToString().Trim();
            if (text.Length > MaximumTextLength)
            {
                // A surrogate pair is never cut in half.
                var length = char.IsHighSurrogate(text[MaximumTextLength - 1]) ? MaximumTextLength - 1 : MaximumTextLength;
                text = text[..length].TrimEnd();
            }

            return text.Length == 0 ? null : text;
        }

        private static string FormatMacAddress(ReadOnlySpan<byte> bytes)
        {
            Span<char> characters = stackalloc char[MacAddressLength * 3 - 1];
            for (var index = 0; index < MacAddressLength; index++)
            {
                var position = index * 3;
                characters[position] = HexDigits[bytes[index] >> 4];
                characters[position + 1] = HexDigits[bytes[index] & 0xF];
                if (index < MacAddressLength - 1)
                {
                    characters[position + 2] = ':';
                }
            }

            return new string(characters);
        }
    }

    /// <summary>
    /// Reads the next entry and advances past it; false at the end or, leaving the rest in place, on a truncated entry.
    /// </summary>
    private static bool TryReadEntry(ref ReadOnlySpan<byte> entries, out byte type, out ReadOnlySpan<byte> value)
    {
        type = 0;
        value = default;
        if (entries.Length < TlvHeaderLength)
        {
            return false;
        }

        var valueLength = BinaryPrimitives.ReadUInt16BigEndian(entries.Slice(1, 2));
        if (entries.Length - TlvHeaderLength < valueLength)
        {
            return false;
        }

        type = entries[0];
        value = entries.Slice(TlvHeaderLength, valueLength);
        entries = entries[(TlvHeaderLength + valueLength)..];
        return true;
    }
}
