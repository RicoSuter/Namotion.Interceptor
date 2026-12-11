using System.Diagnostics.CodeAnalysis;

namespace HomeBlaze.Abstractions.Networking;

/// <summary>
/// Reads six byte MAC addresses in the notations devices report them: colon groups (<c>AA:BB:CC:DD:EE:FF</c>), dash
/// groups (<c>aa-bb-cc-dd-ee-ff</c>), dot groups (<c>aabb.ccdd.eeff</c>) or no separators (<c>aabbccddeeff</c>), in
/// any case and with surrounding white space. Any other input, such as mixed separators, is not a MAC address.
/// <see cref="MacAddressComparison"/> follows the same rule.
/// </summary>
public static class MacAddresses
{
    private const int ByteCount = 6;
    private const int CanonicalLength = ByteCount * 3 - 1;

    /// <returns>
    /// The address in upper case with colons (<c>AA:BB:CC:DD:EE:FF</c>), or null when it is not a MAC address.
    /// </returns>
    public static string? Normalize(string? macAddress)
    {
        if (!TryParse(macAddress, out var address))
        {
            return null;
        }

        return IsCanonical(macAddress) ? macAddress : string.Create(CanonicalLength, address, static (characters, value) =>
        {
            for (var index = 0; index < ByteCount; index++)
            {
                var part = (int)(value >> ((ByteCount - 1 - index) * 8)) & 0xFF;
                var position = index * 3;
                characters[position] = ToHexDigit(part >> 4);
                characters[position + 1] = ToHexDigit(part & 0xF);
                if (position + 2 < CanonicalLength)
                {
                    characters[position + 2] = ':';
                }
            }
        });
    }

    /// <returns>
    /// Whether the address is locally administered rather than assigned by the manufacturer, as a private (randomized)
    /// address and the address of a virtual adapter are; false when it is not a MAC address.
    /// </returns>
    public static bool IsLocallyAdministered(string? macAddress) =>
        TryParse(macAddress, out var address) && ((address >> ((ByteCount - 1) * 8)) & 0b10) != 0;

    /// <summary>
    /// Parses a MAC address in one of the notations of <see cref="MacAddresses"/> into its 48 bits.
    /// </summary>
    internal static bool TryParse([NotNullWhen(true)] string? macAddress, out ulong address)
    {
        address = 0;
        if (macAddress is null)
        {
            return false;
        }

        var characters = macAddress.AsSpan().Trim();
        var (groupLength, separator) = characters.Length switch
        {
            ByteCount * 2 => (ByteCount * 2, '\0'),
            ByteCount * 2 + 2 => (4, '.'),
            CanonicalLength => (2, characters[2]),
            _ => (0, '\0')
        };

        if (groupLength == 0 || characters.Length == CanonicalLength && separator is not (':' or '-'))
        {
            return false;
        }

        for (var index = 0; index < characters.Length; index++)
        {
            var character = characters[index];
            if (separator != '\0' && (index + 1) % (groupLength + 1) == 0)
            {
                if (character != separator)
                {
                    return false;
                }
            }
            else if (char.IsAsciiHexDigit(character))
            {
                address = (address << 4) | (uint)FromHexDigit(character);
            }
            else
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsCanonical(string macAddress)
    {
        if (macAddress.Length != CanonicalLength || macAddress[2] != ':')
        {
            return false;
        }

        foreach (var character in macAddress)
        {
            if (char.IsAsciiLetterLower(character))
            {
                return false;
            }
        }

        return true;
    }

    private static int FromHexDigit(char character) =>
        character <= '9' ? character - '0' : (character | 0x20) - 'a' + 10;

    private static char ToHexDigit(int value) => (char)(value < 10 ? '0' + value : 'A' + value - 10);
}
