using System.Diagnostics.CodeAnalysis;

namespace HomeBlaze.Virtual.Json;

/// <summary>
/// Reads a duration from a number of seconds, from ISO 8601 text such as <c>PT1H30M</c>, or from <c>d.hh:mm:ss</c> text such as <c>1.05:07:29</c>.
/// Both text forms take a leading <c>-</c> for a negative duration, reject spaces around the value, and accept a fraction only on seconds,
/// with a dot and 1 to 7 digits.
/// </summary>
internal static class DurationParser
{
    /// <summary>The number of seconds of <see cref="TimeSpan.MinValue"/>, the smallest duration.</summary>
    internal const decimal MinimumSeconds = -922337203685.4775808m;

    /// <summary>The number of seconds of <see cref="TimeSpan.MaxValue"/>, the largest duration.</summary>
    internal const decimal MaximumSeconds = 922337203685.4775807m;

    internal const string TooLargeMessage = "The duration is too large.";

    private const string NotADurationMessage = "The text is not a duration. Use ISO 8601, such as PT1H30M, or d.hh:mm:ss, such as 1.05:07:29.";
    private const string NotAnIsoDurationMessage = "The text is not an ISO 8601 duration in days, hours, minutes and seconds, such as PT1H30M or P1DT2H.";
    private const string YearsOrMonthsMessage = "The duration has years or months, which have no fixed length. Use days instead, such as P30D.";
    private const string WeeksMessage = "The duration has weeks, which are not supported. Use days instead, such as P7D.";
    private const string FractionMessage = "Only seconds can have a fraction, with a dot and 1 to 7 digits, such as PT0.5S or 00:00:00.5.";
    private const string WhiteSpaceMessage = "The text has spaces or line breaks around the duration.";
    private const int MaximumFractionDigits = 7;

    // The ranks of the ISO 8601 designators, in the order they must appear.
    private const int NoRank = -1;
    private const int YearsRank = 0;
    private const int MonthsRank = 1;
    private const int WeeksRank = 2;
    private const int DaysRank = 3;
    private const int HoursRank = 4;
    private const int MinutesRank = 5;
    private const int SecondsRank = 6;

    /// <summary>Turns a number of seconds into a duration, truncated toward zero to a tick. False when it is out of range.</summary>
    public static bool TryFromSeconds(decimal seconds, out TimeSpan duration, [NotNullWhen(false)] out string? error)
    {
        if (seconds is >= MinimumSeconds and <= MaximumSeconds)
        {
            duration = TimeSpan.FromTicks((long)(seconds * TimeSpan.TicksPerSecond));
            error = null;
            return true;
        }

        duration = default;
        error = TooLargeMessage;
        return false;
    }

    /// <summary>
    /// Reads <c>[-]P[nD][T[nH][nM][n[.f]S]]</c> or <c>[-][d.]h[h]:mm:ss[.f]</c>. False with an error for any other text,
    /// also for years, months and weeks, and for a duration out of range.
    /// </summary>
    public static bool TryParse(string text, out TimeSpan duration, [NotNullWhen(false)] out string? error)
    {
        duration = default;
        if (text.Length > 0 && (char.IsWhiteSpace(text[0]) || char.IsWhiteSpace(text[^1])))
        {
            error = WhiteSpaceMessage;
            return false;
        }

        var unsigned = text.AsSpan();
        var isNegative = unsigned.StartsWith('-');
        if (isNegative)
        {
            unsigned = unsigned[1..];
        }

        var isParsed = unsigned.StartsWith('P')
            ? TryParseIso(unsigned[1..], out var seconds, out error)
            : TryParseConstant(unsigned, out seconds, out error);

        return isParsed && TryFromSeconds(isNegative ? -seconds : seconds, out duration, out error);
    }

    /// <summary>Reads the part after the <c>P</c> of an ISO 8601 duration as a number of seconds.</summary>
    private static bool TryParseIso(ReadOnlySpan<char> text, out decimal seconds, [NotNullWhen(false)] out string? error)
    {
        seconds = 0m;
        error = text.IsEmpty ? NotAnIsoDurationMessage : null;

        var isTooLarge = false;
        var isTime = false;
        var previousRank = NoRank;
        var index = 0;
        while (error is null && index < text.Length)
        {
            if (text[index] == 'T' && !isTime)
            {
                isTime = true;
                index++;
                error = index == text.Length ? NotAnIsoDurationMessage : null;
                continue;
            }

            error = ReadIsoComponent(text, ref index, isTime, ref previousRank, ref isTooLarge, ref seconds);
        }

        if (error is null && isTooLarge)
        {
            error = TooLargeMessage;
        }

        return error is null;
    }

    /// <summary>Reads a number with its designator, such as <c>30M</c>, and adds its seconds. Returns the error, or null.</summary>
    private static string? ReadIsoComponent(ReadOnlySpan<char> text, ref int index, bool isTime, ref int previousRank, ref bool isTooLarge, ref decimal seconds)
    {
        var start = index;
        var number = ReadWholeNumber(text, ref index, out var digitCount, ref isTooLarge);
        var hasFraction = HasFractionSeparator(text, index);
        var fraction = 0m;
        var isFractionValid = !hasFraction || TryReadFraction(text, ref index, digitCount > 0, out fraction);
        if (index == start || index == text.Length)
        {
            return NotAnIsoDurationMessage;
        }

        var rank = GetRank(text[index], isTime);
        index++;

        var error = GetIsoComponentError(rank, previousRank, isFractionValid && (!hasFraction || rank == SecondsRank));
        previousRank = rank;
        seconds += number * GetUnitSeconds(rank) + fraction;
        return error;
    }

    private static string? GetIsoComponentError(int rank, int previousRank, bool isFractionAccepted) => rank switch
    {
        NoRank => NotAnIsoDurationMessage,
        YearsRank or MonthsRank => YearsOrMonthsMessage,
        WeeksRank => WeeksMessage,
        _ when rank <= previousRank => NotAnIsoDurationMessage,
        _ when !isFractionAccepted => FractionMessage,
        _ => null
    };

    /// <summary>Reads <c>[d.]h[h]:mm:ss[.f]</c>, the constant format of <see cref="TimeSpan"/> without its sign, as a number of seconds.</summary>
    private static bool TryParseConstant(ReadOnlySpan<char> text, out decimal seconds, [NotNullWhen(false)] out string? error)
    {
        seconds = 0m;
        error = NotADurationMessage;

        // A bare number could mean seconds or days, so hours, minutes and seconds are all required.
        var isTooLarge = false;
        var index = 0;
        if (!TryReadDaysAndHours(text, ref index, ref isTooLarge, out var days, out var hours) ||
            !TryReadTwoDigits(text, ref index, out var minutes) ||
            !TryReadTwoDigits(text, ref index, out var wholeSeconds))
        {
            return false;
        }

        var fraction = 0m;
        if (HasFractionSeparator(text, index) && !TryReadFraction(text, ref index, hasWholeDigits: true, out fraction))
        {
            error = FractionMessage;
            return false;
        }

        if (index != text.Length)
        {
            return false;
        }

        if (isTooLarge)
        {
            error = TooLargeMessage;
            return false;
        }

        seconds = days * 86400m + hours * 3600m + minutes * 60m + wholeSeconds + fraction;
        error = null;
        return true;
    }

    /// <summary>Reads <c>[d.]h[h]</c> with hours up to 23.</summary>
    private static bool TryReadDaysAndHours(ReadOnlySpan<char> text, ref int index, ref bool isTooLarge, out decimal days, out decimal hours)
    {
        days = 0m;
        hours = ReadWholeNumber(text, ref index, out var digitCount, ref isTooLarge);
        if (digitCount > 0 && index < text.Length && text[index] == '.')
        {
            index++;
            days = hours;
            hours = ReadWholeNumber(text, ref index, out digitCount, ref isTooLarge);
        }

        return digitCount is 1 or 2 && hours <= 23;
    }

    private static bool HasFractionSeparator(ReadOnlySpan<char> text, int index)
    {
        return index < text.Length && text[index] is '.' or ',';
    }

    /// <summary>Reads the ASCII digits at the index, sets <paramref name="isTooLarge"/> when they exceed the seconds of any duration.</summary>
    private static decimal ReadWholeNumber(ReadOnlySpan<char> text, ref int index, out int digitCount, ref bool isTooLarge)
    {
        var start = index;
        var number = 0m;
        while (index < text.Length && char.IsAsciiDigit(text[index]))
        {
            // Every unit is at least a second, so a larger number is out of range; capping it keeps the sum from overflowing.
            if (!isTooLarge)
            {
                number = number * 10m + (text[index] - '0');
                isTooLarge = number > -MinimumSeconds;
            }

            index++;
        }

        digitCount = index - start;
        return number;
    }

    /// <summary>Reads a separator and the digits after it. False unless there are whole digits before it, and it is a dot with 1 to 7 digits.</summary>
    private static bool TryReadFraction(ReadOnlySpan<char> text, ref int index, bool hasWholeDigits, out decimal fraction)
    {
        fraction = 0m;
        var separator = text[index];
        index++;

        var start = index;
        var digits = 0;
        while (index < text.Length && char.IsAsciiDigit(text[index]))
        {
            if (index - start < MaximumFractionDigits)
            {
                digits = digits * 10 + (text[index] - '0');
            }

            index++;
        }

        var digitCount = index - start;
        if (!hasWholeDigits || separator != '.' || digitCount is 0 or > MaximumFractionDigits)
        {
            return false;
        }

        fraction = new decimal(digits, 0, 0, false, (byte)digitCount);
        return true;
    }

    /// <summary>Reads a colon and two digits up to 59.</summary>
    private static bool TryReadTwoDigits(ReadOnlySpan<char> text, ref int index, out int value)
    {
        value = 0;
        if (index + 3 > text.Length || text[index] != ':' || !char.IsAsciiDigit(text[index + 1]) || !char.IsAsciiDigit(text[index + 2]))
        {
            return false;
        }

        value = (text[index + 1] - '0') * 10 + (text[index + 2] - '0');
        index += 3;
        return value <= 59;
    }

    private static int GetRank(char designator, bool isTime) => (designator, isTime) switch
    {
        ('Y', false) => YearsRank,
        ('M', false) => MonthsRank,
        ('W', false) => WeeksRank,
        ('D', false) => DaysRank,
        ('H', true) => HoursRank,
        ('M', true) => MinutesRank,
        ('S', true) => SecondsRank,
        _ => NoRank
    };

    private static decimal GetUnitSeconds(int rank) => rank switch
    {
        DaysRank => 86400m,
        HoursRank => 3600m,
        MinutesRank => 60m,
        _ => 1m
    };
}
