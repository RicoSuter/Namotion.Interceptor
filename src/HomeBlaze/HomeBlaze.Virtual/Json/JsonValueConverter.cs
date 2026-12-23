using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using HomeBlaze.Virtual.Model;

namespace HomeBlaze.Virtual.Json;

/// <summary>Turns a JSON element into the CLR value of a data type. Null is no value and no error. The value never refers to the element.</summary>
internal static class JsonValueConverter
{
    private const NumberStyles TextNumberStyles = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent;
    internal const decimal MaxSeconds = 922337203685.4775807m;
    internal const decimal MinSeconds = -922337203685.4775808m;
    internal const string DurationTooLargeMessage = "The duration is too large.";
    private const string NumberOutOfRangeMessage = "The number is too large or too precise.";
    private const string NotZeroOrOneMessage = "The number is not 0 or 1.";
    private const string FirstItemHint = " Add an index such as [0] to the query to take the first item.";

    public static bool TryConvert(JsonElement element, VirtualDataType dataType, out object? value, [NotNullWhen(false)] out string? error)
    {
        value = null;
        error = null;

        if (element.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return true;
        }

        if (element.ValueKind is JsonValueKind.Array or JsonValueKind.Object)
        {
            error = element.ValueKind == JsonValueKind.Array
                ? $"The result is an array, not {Describe(dataType)}.{FirstItemHint}"
                : $"The result is an object, not {Describe(dataType)}.";
            return false;
        }

        return TryConvertScalar(element, dataType, out value, out error);
    }

    /// <summary>Turns a computed number, such as a count or a sum, into the CLR value of a data type.</summary>
    public static bool TryConvert(decimal number, VirtualDataType dataType, out object? value, [NotNullWhen(false)] out string? error)
    {
        value = null;
        error = null;

        switch (dataType)
        {
            case VirtualDataType.Number:
                value = number;
                return true;
            case VirtualDataType.Boolean:
                return TryConvertBoolean(number, out value, out error);
            case VirtualDataType.Text:
                value = number.ToString(CultureInfo.InvariantCulture);
                return true;
            case VirtualDataType.Duration:
                return TryConvertDuration(number, out value, out error);
            case VirtualDataType.DateTime:
                error = "The result is a number, not a date and time as text.";
                return false;
            default:
                throw new ArgumentOutOfRangeException(nameof(dataType), dataType, null);
        }
    }

    /// <summary>Names the kind of a JSON value in an error message.</summary>
    public static string DescribeKind(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.String => "text",
        JsonValueKind.Number => "a number",
        JsonValueKind.Array => "an array",
        JsonValueKind.Object => "an object",
        _ => "true or false"
    };

    /// <summary>Reads a JSON number as a decimal; false with an error when it does not fit.</summary>
    public static bool TryGetNumber(JsonElement element, out decimal number, [NotNullWhen(false)] out string? error)
    {
        error = element.TryGetDecimal(out number) ? null : NumberOutOfRangeMessage;
        return error is null;
    }

    private static bool TryConvertScalar(JsonElement element, VirtualDataType dataType, out object? value, [NotNullWhen(false)] out string? error)
    {
        return dataType switch
        {
            VirtualDataType.Number => TryConvertNumber(element, out value, out error),
            VirtualDataType.Boolean => TryConvertBoolean(element, out value, out error),
            VirtualDataType.Text => TryConvertText(element, out value, out error),
            VirtualDataType.Duration => TryConvertDuration(element, out value, out error),
            VirtualDataType.DateTime => TryConvertDateTime(element, out value, out error),
            _ => throw new ArgumentOutOfRangeException(nameof(dataType), dataType, null)
        };
    }

    private static bool TryConvertNumber(JsonElement element, out object? value, [NotNullWhen(false)] out string? error)
    {
        value = null;
        error = null;

        if (element.ValueKind == JsonValueKind.Number)
        {
            if (!TryGetNumber(element, out var number, out error))
            {
                return false;
            }

            value = number;
            return true;
        }

        if (element.ValueKind == JsonValueKind.String)
        {
            if (!TryGetText(element, out var text, out error))
            {
                return false;
            }

            if (decimal.TryParse(text, TextNumberStyles, CultureInfo.InvariantCulture, out var parsed))
            {
                value = parsed;
                return true;
            }

            // A double has the larger range, but also takes names such as NaN.
            error = text.AsSpan().ContainsAnyInRange('0', '9') && double.TryParse(text, TextNumberStyles, CultureInfo.InvariantCulture, out _)
                ? NumberOutOfRangeMessage
                : "The text is not a number. Only digits, a sign, a decimal point and an exponent are accepted.";
            return false;
        }

        error = $"The result is {DescribeKind(element)}, not a number.";
        return false;
    }

    private static bool TryConvertBoolean(JsonElement element, out object? value, [NotNullWhen(false)] out string? error)
    {
        value = null;
        error = null;

        switch (element.ValueKind)
        {
            case JsonValueKind.True:
                value = true;
                return true;
            case JsonValueKind.False:
                value = false;
                return true;
            case JsonValueKind.Number when element.TryGetDecimal(out var number):
                return TryConvertBoolean(number, out value, out error);
            case JsonValueKind.Number:
                error = NotZeroOrOneMessage;
                return false;
            default:
                error = $"The result is {DescribeKind(element)}, not true or false.";
                return false;
        }
    }

    private static bool TryConvertBoolean(decimal number, out object? value, [NotNullWhen(false)] out string? error)
    {
        if (number is 0m or 1m)
        {
            value = number == 1m;
            error = null;
            return true;
        }

        value = null;
        error = NotZeroOrOneMessage;
        return false;
    }

    private static bool TryConvertText(JsonElement element, out object? value, [NotNullWhen(false)] out string? error)
    {
        value = null;
        error = null;
        if (element.ValueKind != JsonValueKind.String)
        {
            value = element.GetRawText();
            return true;
        }

        if (!TryGetText(element, out var text, out error))
        {
            return false;
        }

        value = text;
        return true;
    }

    private static bool TryConvertDuration(JsonElement element, out object? value, [NotNullWhen(false)] out string? error)
    {
        value = null;
        error = null;

        if (element.ValueKind == JsonValueKind.Number)
        {
            if (element.TryGetDecimal(out var seconds))
            {
                return TryConvertDuration(seconds, out value, out error);
            }

            error = DurationTooLargeMessage;
            return false;
        }

        if (element.ValueKind != JsonValueKind.String)
        {
            error = $"The result is {DescribeKind(element)}, not a duration.";
            return false;
        }

        if (!TryGetText(element, out var text, out error))
        {
            return false;
        }

        if (IsoDuration.IsIsoDuration(text))
        {
            return IsoDuration.TryParseSeconds(text, out var seconds, out error) && TryConvertDuration(seconds, out value, out error);
        }

        // The constant format reads a bare number as days, so it needs hours, minutes and seconds.
        if (text.AsSpan().Count(':') == 2 && TimeSpan.TryParseExact(text, "c", CultureInfo.InvariantCulture, out var duration))
        {
            value = duration;
            return true;
        }

        error = "The text is not a duration. Use ISO 8601, such as PT1H30M, or d.hh:mm:ss, such as 1.05:07:29.";
        return false;
    }

    private static bool TryConvertDuration(decimal seconds, out object? value, [NotNullWhen(false)] out string? error)
    {
        if (seconds is >= MinSeconds and <= MaxSeconds)
        {
            value = TimeSpan.FromTicks((long)(seconds * TimeSpan.TicksPerSecond));
            error = null;
            return true;
        }

        value = null;
        error = DurationTooLargeMessage;
        return false;
    }

    private static bool TryConvertDateTime(JsonElement element, out object? value, [NotNullWhen(false)] out string? error)
    {
        value = null;
        error = null;

        if (element.ValueKind != JsonValueKind.String)
        {
            error = $"The result is {DescribeKind(element)}, not a date and time as text.";
            return false;
        }

        if (!TryGetText(element, out var text, out error))
        {
            return false;
        }

        if (HasOffset(text) && element.TryGetDateTimeOffset(out var dateTime))
        {
            value = dateTime;
            return true;
        }

        error = "The text is not a date and time in ISO 8601 with Z or an offset, such as 2026-12-20T14:00:00Z.";
        return false;
    }

    /// <summary>Reads a string value. False when it has an unpaired surrogate escape and so cannot be read.</summary>
    public static bool TryGetText(JsonElement element, [NotNullWhen(true)] out string? text, [NotNullWhen(false)] out string? error)
    {
        try
        {
            text = element.GetString()!;
            error = null;
            return true;
        }
        catch (InvalidOperationException)
        {
            text = null;
            error = "The text is not valid.";
            return false;
        }
    }

    private static bool HasOffset(string text)
    {
        if (text.EndsWith('Z') || text.EndsWith('z'))
        {
            return true;
        }

        // The date has dashes as well, so a sign at this position needs the time part before it.
        return text.Length > 6 && text[^3] == ':' && (text[^6] is '+' or '-') && text.Contains('T', StringComparison.OrdinalIgnoreCase);
    }

    private static string Describe(VirtualDataType dataType) => dataType switch
    {
        VirtualDataType.Number => "a number",
        VirtualDataType.Boolean => "true or false",
        VirtualDataType.Text => "text",
        VirtualDataType.Duration => "a duration",
        _ => "a date and time"
    };
}
