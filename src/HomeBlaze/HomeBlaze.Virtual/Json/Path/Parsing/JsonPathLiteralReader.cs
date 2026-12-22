using System.Globalization;
using System.Text;
using System.Text.Json;
using HomeBlaze.Virtual.Json.Path.Filters;

namespace HomeBlaze.Virtual.Json.Path.Parsing;

/// <summary>Reads string, number and keyword literals as defined by RFC 9535.</summary>
internal static class JsonPathLiteralReader
{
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

        return decimal.TryParse(reader.Slice(start), NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
            ? number
            : throw JsonPathReader.Unsupported("a number that is too large", start);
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
