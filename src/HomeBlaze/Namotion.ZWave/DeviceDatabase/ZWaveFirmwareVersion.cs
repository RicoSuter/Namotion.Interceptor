using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Namotion.ZWave.DeviceDatabase;

/// <summary>
/// A firmware or SDK version (major.minor, with an optional patch), compared part by part as numbers.
/// </summary>
public readonly record struct ZWaveFirmwareVersion(byte Major, byte Minor, byte Patch = 0) : IComparable<ZWaveFirmwareVersion>
{
    /// <summary>
    /// Parses "major", "major.minor" or "major.minor.patch" with each part from 0 to 255; missing parts are 0.
    /// </summary>
    public static bool TryParse([NotNullWhen(true)] string? text, out ZWaveFirmwareVersion version)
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
            if (!byte.TryParse(text.AsSpan(parts[index]), NumberStyles.None, CultureInfo.InvariantCulture, out values[index]))
            {
                return false;
            }
        }

        version = new ZWaveFirmwareVersion(values[0], values[1], values[2]);
        return true;
    }

    /// <inheritdoc />
    public int CompareTo(ZWaveFirmwareVersion other)
        => (Major, Minor, Patch).CompareTo((other.Major, other.Minor, other.Patch));

    public static bool operator <(ZWaveFirmwareVersion left, ZWaveFirmwareVersion right) => left.CompareTo(right) < 0;

    public static bool operator >(ZWaveFirmwareVersion left, ZWaveFirmwareVersion right) => left.CompareTo(right) > 0;

    public static bool operator <=(ZWaveFirmwareVersion left, ZWaveFirmwareVersion right) => left.CompareTo(right) <= 0;

    public static bool operator >=(ZWaveFirmwareVersion left, ZWaveFirmwareVersion right) => left.CompareTo(right) >= 0;

    /// <summary>Formats as "major.minor", with ".patch" when the patch is not 0.</summary>
    public override string ToString() => Patch == 0
        ? string.Create(CultureInfo.InvariantCulture, $"{Major}.{Minor}")
        : string.Create(CultureInfo.InvariantCulture, $"{Major}.{Minor}.{Patch}");
}
