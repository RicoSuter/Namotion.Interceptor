using System.Globalization;

namespace Namotion.Devices.Nut.Mapping;

internal static class NutVariableMapper
{
    private const NumberStyles NumberStyle =
        NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite | NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;

    /// <summary>
    /// Parses a NUT number with the invariant culture, null when the text is blank or not a number.
    /// </summary>
    internal static decimal? ParseDecimal(string? value)
    {
        return decimal.TryParse(value, NumberStyle, CultureInfo.InvariantCulture, out var result) ? result : null;
    }

    /// <summary>
    /// Whether the space separated <c>ups.status</c> contains the token, null when the status is missing.
    /// </summary>
    internal static bool? HasStatusToken(string? status, string token)
    {
        if (status is null)
        {
            return null;
        }

        var remaining = status.AsSpan();
        while (true)
        {
            remaining = remaining.TrimStart();
            if (remaining.IsEmpty)
            {
                return false;
            }

            var end = 0;
            while (end < remaining.Length && !char.IsWhiteSpace(remaining[end]))
            {
                end++;
            }

            if (remaining[..end].Equals(token, StringComparison.Ordinal))
            {
                return true;
            }

            remaining = remaining[end..];
        }
    }
}
