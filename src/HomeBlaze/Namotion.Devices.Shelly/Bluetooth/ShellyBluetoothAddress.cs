using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Namotion.Devices.Shelly.Bluetooth;

/// <summary>
/// Reads and formats Bluetooth MAC addresses: six hex bytes in any case, with a colon or hyphen between every two bytes
/// or no separator at all, surrounding white space ignored. The normalized form is upper case with colons, such as
/// <c>7C:C6:B6:12:34:56</c>.
/// </summary>
internal static class ShellyBluetoothAddress
{
    /// <summary>The number of bytes of a MAC address.</summary>
    public const int ByteLength = 6;

    /// <summary>Normalizes an address to upper case with colons.</summary>
    public static bool TryNormalize(string? value, [NotNullWhen(true)] out string? normalizedAddress)
    {
        Span<byte> bytes = stackalloc byte[ByteLength];
        if (!TryParse(value, bytes))
        {
            normalizedAddress = null;
            return false;
        }

        normalizedAddress = Format(bytes);
        return true;
    }

    /// <summary>Reads an address into six bytes in the order of its text form.</summary>
    public static bool TryParse(string? value, Span<byte> bytes)
    {
        if (bytes.Length != ByteLength)
            throw new ArgumentException("A MAC address has six bytes.", nameof(bytes));

        if (value is null)
            return false;

        var text = value.AsSpan().Trim();
        var step = text.Length switch
        {
            12 => 2,
            17 => 3,
            _ => 0
        };
        if (step == 0)
            return false;

        for (var index = 0; index < ByteLength; index++)
        {
            var offset = index * step;
            if (step == 3 && index < ByteLength - 1 && text[offset + 2] is not (':' or '-'))
                return false;

            if (!byte.TryParse(text.Slice(offset, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out bytes[index]))
                return false;
        }

        return true;
    }

    /// <summary>Formats six bytes in upper case with colons.</summary>
    public static string Format(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length != ByteLength)
            throw new ArgumentException("A MAC address has six bytes.", nameof(bytes));

        Span<char> text = stackalloc char[ByteLength * 3 - 1];
        for (var index = 0; index < ByteLength; index++)
        {
            bytes[index].TryFormat(text.Slice(index * 3, 2), out _, "X2", CultureInfo.InvariantCulture);
            if (index < ByteLength - 1)
                text[index * 3 + 2] = ':';
        }

        return new string(text);
    }
}
