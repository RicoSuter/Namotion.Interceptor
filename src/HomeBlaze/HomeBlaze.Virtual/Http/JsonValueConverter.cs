using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using HomeBlaze.Virtual.Model;

namespace HomeBlaze.Virtual.Http;

/// <summary>Turns a JSON element into the CLR value of a data type. Null is no value and no error. The value never refers to the element.</summary>
internal static class JsonValueConverter
{
    private const NumberStyles TextNumberStyles = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent;
    private const decimal MaxSeconds = 922337203685.4775807m;
    private const decimal MinSeconds = -922337203685.4775808m;
    private const string NumberOutOfRangeMessage = "The number is too large or too precise.";
    private const string FirstItemHint = " Append \" | [0]\" to the query to take the first item.";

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
                ? $"The result is a list, not {Describe(dataType)}.{FirstItemHint}"
                : $"The result is an object, not {Describe(dataType)}.";
            return false;
        }

        return TryConvertScalar(element, dataType, out value, out error);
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
            if (element.TryGetDecimal(out var number))
            {
                value = number;
                return true;
            }

            error = NumberOutOfRangeMessage;
            return false;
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
            case JsonValueKind.Number when element.TryGetDecimal(out var number) && number is 0m or 1m:
                value = number == 1m;
                return true;
            case JsonValueKind.Number:
                error = "The number is not 0 or 1.";
                return false;
            default:
                error = $"The result is {DescribeKind(element)}, not true or false.";
                return false;
        }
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

        if (element.ValueKind != JsonValueKind.Number)
        {
            error = $"The result is {DescribeKind(element)}, not a number of seconds.";
            return false;
        }

        if (element.TryGetDecimal(out var seconds) && seconds >= MinSeconds && seconds <= MaxSeconds)
        {
            value = TimeSpan.FromTicks((long)(seconds * TimeSpan.TicksPerSecond));
            return true;
        }

        error = "The number of seconds is too large.";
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

    private static bool TryGetText(JsonElement element, [NotNullWhen(true)] out string? text, [NotNullWhen(false)] out string? error)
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
        VirtualDataType.Duration => "a number of seconds",
        _ => "a date and time"
    };

    private static string DescribeKind(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.String => "text",
        JsonValueKind.Number => "a number",
        _ => "true or false"
    };
}
