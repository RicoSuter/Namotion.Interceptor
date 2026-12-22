using System.Collections.Immutable;
using System.Text.RegularExpressions;
using HomeBlaze.Virtual.Json.Path.Filters;

namespace HomeBlaze.Virtual.Json.Path.Parsing;

/// <summary>Parses the expression of a filter selector: comparisons and <c>search()</c> calls joined with <c>&amp;&amp;</c>.</summary>
internal static class JsonPathFilterParser
{
    // The two-character operators come first, as "<" and ">" are their prefixes.
    private static readonly (string Text, JsonPathComparisonOperator Operator)[] Operators =
    [
        ("==", JsonPathComparisonOperator.Equal),
        ("!=", JsonPathComparisonOperator.NotEqual),
        ("<=", JsonPathComparisonOperator.LessThanOrEqual),
        (">=", JsonPathComparisonOperator.GreaterThanOrEqual),
        ("<", JsonPathComparisonOperator.LessThan),
        (">", JsonPathComparisonOperator.GreaterThan)
    ];

    /// <summary>Reads the expression after the <c>?</c>.</summary>
    public static JsonPathFilterSegment ReadFilter(JsonPathReader reader)
    {
        var terms = ImmutableArray.CreateBuilder<JsonPathFilterTerm>();
        do
        {
            reader.SkipBlanks();
            terms.Add(ReadTerm(reader));
            reader.SkipBlanks();
        }
        while (reader.TryRead("&&"));

        RejectOr(reader);
        return new JsonPathFilterSegment(terms.ToImmutable());
    }

    private static JsonPathFilterTerm ReadTerm(JsonPathReader reader)
    {
        RejectUnsupportedOperand(reader);
        if (reader.Current == '@')
        {
            return ReadPathComparison(reader);
        }

        var start = reader.Position;
        var name = reader.ReadName();
        if (name.Length > 0 && reader.Current == '(')
        {
            return name == "search"
                ? ReadSearch(reader)
                : throw JsonPathReader.Unsupported($"the function '{name}'", start);
        }

        // Not a function call, so read the same text again as a literal.
        reader.Advance(start - reader.Position);
        return ReadLiteralComparison(reader);
    }

    private static JsonPathComparison ReadPathComparison(JsonPathReader reader)
    {
        var start = reader.Position;
        var path = ReadPath(reader);
        if (!TryReadOperator(reader, out var comparisonOperator))
        {
            RejectOr(reader);
            throw JsonPathReader.Unsupported("a filter term without a comparison or search()", start);
        }

        reader.SkipBlanks();
        RejectUnsupportedOperand(reader);
        if (reader.Current == '@')
        {
            throw JsonPathReader.Unsupported("a comparison of two '@' paths", reader.Position);
        }

        return new JsonPathComparison(path, comparisonOperator, JsonPathLiteralReader.ReadLiteral(reader));
    }

    private static JsonPathComparison ReadLiteralComparison(JsonPathReader reader)
    {
        var literal = JsonPathLiteralReader.ReadLiteral(reader);
        reader.SkipBlanks();
        if (!TryReadOperator(reader, out var comparisonOperator))
        {
            RejectOr(reader);
            throw JsonPathReader.Expected("a comparison operator", reader.Position);
        }

        reader.SkipBlanks();
        RejectUnsupportedOperand(reader);
        return reader.Current == '@'
            ? new JsonPathComparison(ReadPath(reader), Mirror(comparisonOperator), literal)
            : throw JsonPathReader.Expected("an '@' path", reader.Position);
    }

    private static JsonPathSearch ReadSearch(JsonPathReader reader)
    {
        reader.Expect('(');
        reader.SkipBlanks();
        if (reader.Current != '@')
        {
            throw JsonPathReader.Expected("an '@' path", reader.Position);
        }

        var path = ReadPath(reader);
        reader.Expect(',');
        reader.SkipBlanks();
        var pattern = ReadPattern(reader);
        reader.SkipBlanks();
        reader.Expect(')');
        return new JsonPathSearch(path, pattern);
    }

    private static Regex ReadPattern(JsonPathReader reader)
    {
        var start = reader.Position;
        if (reader.Current is not ('\'' or '"'))
        {
            throw JsonPathReader.Unsupported("a search() pattern that is not a string literal", start);
        }

        var pattern = JsonPathLiteralReader.ReadString(reader);
        try
        {
            return new Regex(pattern, RegexOptions.NonBacktracking | RegexOptions.CultureInvariant);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException)
        {
            // NotSupportedException: valid .NET syntax that cannot run without backtracking, such as lookarounds.
            throw JsonPathReader.Unsupported("a search() pattern that does not compile", start);
        }
    }

    private static ImmutableArray<JsonPathSegment> ReadPath(JsonPathReader reader)
    {
        reader.Expect('@');
        return JsonPathParser.ReadFilterPath(reader);
    }

    private static void RejectUnsupportedOperand(JsonPathReader reader)
    {
        var what = reader.Current switch
        {
            '!' => "'!'",
            '(' => "parentheses",
            '$' => "'$' inside a filter",
            _ => null
        };

        if (what is not null)
        {
            throw JsonPathReader.Unsupported(what, reader.Position);
        }
    }

    private static void RejectOr(JsonPathReader reader)
    {
        if (reader.Current == '|' && reader.Peek(1) == '|')
        {
            throw JsonPathReader.Unsupported("'||'", reader.Position);
        }
    }

    private static bool TryReadOperator(JsonPathReader reader, out JsonPathComparisonOperator comparisonOperator)
    {
        foreach (var (text, candidate) in Operators)
        {
            if (reader.TryRead(text))
            {
                comparisonOperator = candidate;
                return true;
            }
        }

        comparisonOperator = default;
        return false;
    }

    private static JsonPathComparisonOperator Mirror(JsonPathComparisonOperator comparisonOperator) =>
        comparisonOperator switch
        {
            JsonPathComparisonOperator.LessThan => JsonPathComparisonOperator.GreaterThan,
            JsonPathComparisonOperator.LessThanOrEqual => JsonPathComparisonOperator.GreaterThanOrEqual,
            JsonPathComparisonOperator.GreaterThan => JsonPathComparisonOperator.LessThan,
            JsonPathComparisonOperator.GreaterThanOrEqual => JsonPathComparisonOperator.LessThanOrEqual,
            _ => comparisonOperator
        };
}
