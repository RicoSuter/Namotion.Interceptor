using System.Globalization;
using System.Text;
using System.Text.Json;
using HomeBlaze.Virtual.Json.Path.Filters;

namespace HomeBlaze.Virtual.Json.Path.Parsing;

/// <summary>Reads string, number and keyword literals as defined by RFC 9535.</summary>
internal static class JsonPathLiteralReader
{
    // The largest coefficient of a decimal, 2^96 - 1.
    private const string MaximumCoefficient = "79228162514264337593543950335";

    public static JsonPathLiteral ReadLiteral(JsonPathReader reader) => reader.Current switch
    {
        '\'' or '"' => new JsonPathLiteral(JsonValueKind.String, ReadString(reader)),
        '-' or (>= '0' and <= '9') => new JsonPathLiteral(JsonValueKind.Number, Number: ReadNumber(reader)),
        _ => ReadKeyword(reader)
    };

    public static string ReadString(JsonPathReader reader)
    {
        var start = reader.Position;
        var quote = reader.Current;
        reader.Advance();

        var builder = new StringBuilder();
        while (!reader.TryRead(quote))
        {
            if (reader.IsAtEnd)
            {
                throw JsonPathReader.Unsupported("a string without an end", start);
            }

            ReadCharacter(reader, quote, builder);
        }

        return builder.ToString();
    }

    private static void ReadCharacter(JsonPathReader reader, char quote, StringBuilder builder)
    {
        if (reader.Current < ' ')
        {
            throw JsonPathReader.Unsupported("a control character in a string", reader.Position);
        }

        if (reader.Current == '\\')
        {
            ReadEscape(reader, quote, builder);
            return;
        }

        builder.Append(reader.Current);
        reader.Advance();
    }

    private static void ReadEscape(JsonPathReader reader, char quote, StringBuilder builder)
    {
        var start = reader.Position;
        var escaped = reader.Peek(1);
        reader.Advance(2);

        if (escaped == 'u')
        {
            ReadUnicodeEscape(reader, start, builder);
            return;
        }

        builder.Append(escaped == quote ? quote : Unescape(escaped, start));
    }

    private static char Unescape(char escaped, int position) => escaped switch
    {
        '\\' or '/' => escaped,
        'b' => '\b',
        'f' => '\f',
        'n' => '\n',
        'r' => '\r',
        't' => '\t',
        _ => throw InvalidEscape(position)
    };

    private static void ReadUnicodeEscape(JsonPathReader reader, int start, StringBuilder builder)
    {
        var first = ReadCodeUnit(reader, start);
        if (!char.IsSurrogate(first))
        {
            builder.Append(first);
            return;
        }

        if (!char.IsHighSurrogate(first) || !reader.TryRead("\\u"))
        {
            throw InvalidEscape(start);
        }

        var second = ReadCodeUnit(reader, start);
        if (!char.IsLowSurrogate(second))
        {
            throw InvalidEscape(start);
        }

        builder.Append(first).Append(second);
    }

    private static char ReadCodeUnit(JsonPathReader reader, int escapeStart)
    {
        var value = 0;
        for (var i = 0; i < 4; i++)
        {
            if (!char.IsAsciiHexDigit(reader.Current))
            {
                throw InvalidEscape(escapeStart);
            }

            value = value * 16 + Convert.ToInt32(char.ToString(reader.Current), 16);
            reader.Advance();
        }

        return (char)value;
    }

    private static decimal ReadNumber(JsonPathReader reader)
    {
        var start = reader.Position;
        if (!TrySkipNumber(reader))
        {
            throw JsonPathReader.Unsupported("an invalid number", start);
        }

        var text = reader.Slice(start);
        if (!decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
        {
            throw JsonPathReader.Unsupported("a number that is too large", start);
        }

        return IsExactDecimal(text)
            ? number
            : throw JsonPathReader.Unsupported("a number that is not exact as a decimal", start);
    }

    // decimal.TryParse rounds a number with more than 28 decimal places or a coefficient beyond 96 bits, so 1e-400 becomes 0.
    private static bool IsExactDecimal(ReadOnlySpan<char> text)
    {
        var exponentIndex = text.IndexOfAny('e', 'E');
        var mantissa = exponentIndex < 0 ? text : text[..exponentIndex];
        var exponent = exponentIndex < 0 ? 0 : ReadExponent(text[(exponentIndex + 1)..]);

        var point = mantissa.IndexOf('.');
        var fractionDigits = point < 0 ? 0 : mantissa.Length - point - 1;
        var integerPart = point < 0 ? mantissa : mantissa[..point];
        var fractionPart = point < 0 ? ReadOnlySpan<char>.Empty : mantissa[(point + 1)..];
        var significant = string.Concat(integerPart.TrimStart('-'), fractionPart).TrimStart('0');
        var coefficient = significant.TrimEnd('0');
        if (coefficient.Length == 0)
        {
            return true;
        }

        var lastDigitExponent = exponent - fractionDigits + (significant.Length - coefficient.Length);
        return lastDigitExponent >= -28 &&
            (coefficient.Length < MaximumCoefficient.Length ||
             (coefficient.Length == MaximumCoefficient.Length && string.CompareOrdinal(coefficient, MaximumCoefficient) <= 0));
    }

    // Clamped so that a long exponent does not overflow; a clamped value is far outside the range of a decimal either way.
    private static long ReadExponent(ReadOnlySpan<char> text)
    {
        var sign = text[0] == '-' ? -1 : 1;
        var value = 0L;
        foreach (var character in text.TrimStart("+-"))
        {
            value = Math.Min(value * 10 + (character - '0'), 1_000_000);
        }

        return sign * value;
    }

    private static bool TrySkipNumber(JsonPathReader reader)
    {
        reader.TryRead('-');

        // A leading zero stands alone, so "01" is not a number.
        var hasInteger = reader.TryRead('0') || TryReadDigits(reader);
        return hasInteger && TrySkipFraction(reader) && TrySkipExponent(reader) && !char.IsAsciiDigit(reader.Current);
    }

    private static bool TrySkipFraction(JsonPathReader reader) => !reader.TryRead('.') || TryReadDigits(reader);

    private static bool TrySkipExponent(JsonPathReader reader)
    {
        if (!reader.TryRead('e') && !reader.TryRead('E'))
        {
            return true;
        }

        _ = reader.TryRead('+') || reader.TryRead('-');
        return TryReadDigits(reader);
    }

    private static bool TryReadDigits(JsonPathReader reader)
    {
        var start = reader.Position;
        while (char.IsAsciiDigit(reader.Current))
        {
            reader.Advance();
        }

        return reader.Position > start;
    }

    private static JsonPathLiteral ReadKeyword(JsonPathReader reader)
    {
        var start = reader.Position;
        return reader.ReadName() switch
        {
            "true" => new JsonPathLiteral(JsonValueKind.True),
            "false" => new JsonPathLiteral(JsonValueKind.False),
            "null" => new JsonPathLiteral(JsonValueKind.Null),
            _ => throw JsonPathReader.Expected("a literal (text, number, true, false or null)", start)
        };
    }

    private static FormatException InvalidEscape(int position) =>
        JsonPathReader.Unsupported("an invalid escape", position);
}
