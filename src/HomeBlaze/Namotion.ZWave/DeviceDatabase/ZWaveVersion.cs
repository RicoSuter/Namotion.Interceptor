using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Namotion.ZWave.DeviceDatabase;

/// <summary>
/// A firmware or Z-Wave SDK version (major.minor, with an optional patch), compared part by part as numbers.
/// </summary>
public readonly record struct ZWaveVersion(byte Major, byte Minor, byte Patch = 0) : IComparable<ZWaveVersion>, IParsable<ZWaveVersion>
{
    /// <summary>
    /// Parses a version in the format of <see cref="TryParse(string?, out ZWaveVersion)"/>.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    /// <exception cref="FormatException"><paramref name="text"/> is no valid version.</exception>
    public static ZWaveVersion Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return TryParse(text, out var version) ? version : throw new FormatException($"'{text}' is no valid version.");
    }

    /// <summary>
    /// Parses "major", "major.minor" or "major.minor.patch"; missing parts are 0. Each part is 0 to 255 in ASCII digits
    /// without a leading zero, as in the zwave-js device files, so "1.08" is no version.
    /// </summary>
    public static bool TryParse([NotNullWhen(true)] string? text, out ZWaveVersion version)
    {
        version = default;
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        // One range more than allowed, so a fourth part is counted instead of being merged into the third.
        Span<Range> parts = stackalloc Range[4];
        var count = text.AsSpan().Split(parts, '.');
        if (count > 3)
        {
            return false;
        }

        Span<byte> values = stackalloc byte[3];
        for (var index = 0; index < count; index++)
        {
            if (!TryParsePart(text.AsSpan(parts[index]), out values[index]))
            {
                return false;
            }
        }

        version = new ZWaveVersion(values[0], values[1], values[2]);
        return true;
    }

    static ZWaveVersion IParsable<ZWaveVersion>.Parse(string s, IFormatProvider? provider) => Parse(s);

    static bool IParsable<ZWaveVersion>.TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out ZWaveVersion result) => TryParse(s, out result);

    // Digits only: byte.TryParse also accepts trailing NUL characters.
    private static bool TryParsePart(ReadOnlySpan<char> part, out byte value)
    {
        value = 0;
        if (part.IsEmpty || part.Length > 3 || (part.Length > 1 && part[0] == '0'))
        {
            return false;
        }

        var number = 0;
        foreach (var character in part)
        {
            if (!char.IsAsciiDigit(character))
            {
                return false;
            }

            number = number * 10 + (character - '0');
        }

        if (number > byte.MaxValue)
        {
            return false;
        }

        value = (byte)number;
        return true;
    }

    /// <inheritdoc />
    public int CompareTo(ZWaveVersion other)
        => (Major, Minor, Patch).CompareTo((other.Major, other.Minor, other.Patch));

    public static bool operator <(ZWaveVersion left, ZWaveVersion right) => left.CompareTo(right) < 0;

    public static bool operator >(ZWaveVersion left, ZWaveVersion right) => left.CompareTo(right) > 0;

    public static bool operator <=(ZWaveVersion left, ZWaveVersion right) => left.CompareTo(right) <= 0;

    public static bool operator >=(ZWaveVersion left, ZWaveVersion right) => left.CompareTo(right) >= 0;

    /// <summary>Formats as "major.minor", with ".patch" when the patch is not 0.</summary>
    public override string ToString() => Patch == 0
        ? string.Create(CultureInfo.InvariantCulture, $"{Major}.{Minor}")
        : string.Create(CultureInfo.InvariantCulture, $"{Major}.{Minor}.{Patch}");
}
