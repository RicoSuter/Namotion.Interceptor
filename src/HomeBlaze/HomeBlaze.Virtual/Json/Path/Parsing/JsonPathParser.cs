using System.Collections.Immutable;
using System.Globalization;

namespace HomeBlaze.Virtual.Json.Path.Parsing;

/// <summary>
/// A recursive descent parser for the JSONPath subset. It throws <see cref="FormatException"/> with a message for
/// the user when the text is not in the subset.
/// </summary>
internal static class JsonPathParser
{
    public static ImmutableArray<JsonPathSegment> Parse(string text)
    {
        if (text.Length == 0)
        {
            throw new FormatException("The query is empty.");
        }

        var reader = new JsonPathReader(text);
        if (!reader.TryRead('$'))
        {
            throw JsonPathReader.Expected("'$'", 0);
        }

        var segments = ImmutableArray.CreateBuilder<JsonPathSegment>();
        while (!reader.IsAtEnd)
        {
            var blankStart = reader.Position;
            reader.SkipBlanks();
            if (reader.IsAtEnd)
            {
                throw JsonPathReader.Unsupported("blank space at the end", blankStart);
            }

            segments.Add(ReadSegment(reader, isInFilter: false));
        }

        return segments.ToImmutable();
    }

    /// <summary>Reads the segments of an <c>@</c> path, which may be none. The cursor is after the <c>@</c>.</summary>
    public static ImmutableArray<JsonPathSegment> ReadFilterPath(JsonPathReader reader)
    {
        var segments = ImmutableArray.CreateBuilder<JsonPathSegment>();
        reader.SkipBlanks();
        while (reader.Current is '.' or '[')
        {
            segments.Add(ReadSegment(reader, isInFilter: true));
            reader.SkipBlanks();
        }

        return segments.ToImmutable();
    }

    private static JsonPathSegment ReadSegment(JsonPathReader reader, bool isInFilter)
    {
        if (reader.TryRead('.'))
        {
            return ReadDotSegment(reader, isInFilter);
        }

        if (!reader.TryRead('['))
        {
            throw JsonPathReader.Expected("'.' or '['", reader.Position);
        }

        reader.SkipBlanks();
        var segment = ReadSelector(reader, isInFilter);
        reader.SkipBlanks();
        ExpectEndOfSelector(reader);
        return segment;
    }

    private static JsonPathSegment ReadDotSegment(JsonPathReader reader, bool isInFilter)
    {
        var start = reader.Position;
        if (reader.Current == '.')
        {
            throw JsonPathReader.Unsupported("'..'", start - 1);
        }

        if (reader.Current == '*')
        {
            RejectInFilter(isInFilter, "a wildcard in an '@' path", start);
            reader.Advance();
            return new JsonPathWildcardSegment();
        }

        var name = reader.ReadName();
        return name.Length > 0
            ? new JsonPathNameSegment(name)
            : throw JsonPathReader.Expected("a member name or '*'", start);
    }

    private static JsonPathSegment ReadSelector(JsonPathReader reader, bool isInFilter)
    {
        var start = reader.Position;
        switch (reader.Current)
        {
            case '\'' or '"':
                return new JsonPathNameSegment(JsonPathLiteralReader.ReadString(reader));

            case >= '0' and <= '9':
                return ReadIndex(reader);

            case '*':
                RejectInFilter(isInFilter, "a wildcard in an '@' path", start);
                reader.Advance();
                return new JsonPathWildcardSegment();

            case '?':
                RejectInFilter(isInFilter, "a filter inside a filter", start);
                reader.Advance();
                return JsonPathFilterParser.ReadFilter(reader);

            case '-':
                throw JsonPathReader.Unsupported("a negative index", start);

            case ':':
                throw JsonPathReader.Unsupported("a slice", start);

            default:
                throw JsonPathReader.Expected("a name, an index, '*' or '?'", start);
        }
    }

    private static JsonPathIndexSegment ReadIndex(JsonPathReader reader)
    {
        var start = reader.Position;
        while (char.IsAsciiDigit(reader.Current))
        {
            reader.Advance();
        }

        var digits = reader.Slice(start);
        if (digits.Length > 1 && digits[0] == '0')
        {
            throw JsonPathReader.Unsupported("an index with a leading zero", start);
        }

        return int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var index)
            ? new JsonPathIndexSegment(index)
            : throw JsonPathReader.Unsupported("an index that is too large", start);
    }

    private static void ExpectEndOfSelector(JsonPathReader reader)
    {
        switch (reader.Current)
        {
            case ':':
                throw JsonPathReader.Unsupported("a slice", reader.Position);

            case ',':
                throw JsonPathReader.Unsupported("a union", reader.Position);

            default:
                reader.Expect(']');
                break;
        }
    }

    private static void RejectInFilter(bool isInFilter, string what, int position)
    {
        if (isInFilter)
        {
            throw JsonPathReader.Unsupported(what, position);
        }
    }
}
