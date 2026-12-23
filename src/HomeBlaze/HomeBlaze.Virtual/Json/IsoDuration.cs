using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.RegularExpressions;

namespace HomeBlaze.Virtual.Json;

/// <summary>Reads an ISO 8601 duration in days, hours, minutes and seconds, such as <c>PT1H30M</c>, <c>P1DT2H</c> or <c>-PT0.5S</c>.</summary>
internal static partial class IsoDuration
{
    /// <summary>True when the text starts like an ISO 8601 duration, with <c>P</c> or <c>-P</c>.</summary>
    public static bool IsIsoDuration(string text)
    {
        return text.StartsWith('P') || text.StartsWith("-P", StringComparison.Ordinal);
    }

    /// <summary>
    /// Reads <c>[-]P[nD][T[nH][nM][n[.n]S]]</c> as a number of seconds. Only seconds have a fraction.
    /// False with an error for any other text, also for years, months and weeks.
    /// </summary>
    public static bool TryParseSeconds(string text, out decimal seconds, [NotNullWhen(false)] out string? error)
    {
        seconds = 0m;
        error = null;

        var match = DurationRegex().Match(text);
        if (!match.Success)
        {
            var timeStart = text.IndexOf('T');
            var datePart = timeStart < 0 ? text.AsSpan() : text.AsSpan(0, timeStart);
            error = datePart.ContainsAny('Y', 'M')
                ? "The duration has years or months, which have no fixed length. Use days instead, such as P30D."
                : "The text is not an ISO 8601 duration in days, hours, minutes and seconds, such as PT1H30M or P1DT2H.";
            return false;
        }

        var total = 0m;
        if (!TryAdd(match.Groups["days"], 86400m, ref total) ||
            !TryAdd(match.Groups["hours"], 3600m, ref total) ||
            !TryAdd(match.Groups["minutes"], 60m, ref total) ||
            !TryAdd(match.Groups["seconds"], 1m, ref total))
        {
            error = JsonValueConverter.DurationTooLargeMessage;
            return false;
        }

        seconds = match.Groups["sign"].Success ? -total : total;
        return true;
    }

    private static bool TryAdd(Group group, decimal unitSeconds, ref decimal total)
    {
        if (!group.Success)
        {
            return true;
        }

        // Each unit is at least a second, so a larger number is out of range and is rejected before it can overflow the sum.
        if (!decimal.TryParse(group.ValueSpan, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number) ||
            number > -JsonValueConverter.MinSeconds)
        {
            return false;
        }

        total += number * unitSeconds;
        return true;
    }

    // At least one part after P, and after T; only seconds have a fraction.
    [GeneratedRegex(@"^(?<sign>-)?P(?!\z)(?:(?<days>[0-9]+)D)?(?:T(?=[0-9])(?:(?<hours>[0-9]+)H)?(?:(?<minutes>[0-9]+)M)?(?:(?<seconds>[0-9]+(?:\.[0-9]+)?)S)?)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex DurationRegex();
}
