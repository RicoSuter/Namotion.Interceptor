namespace HomeBlaze.Virtual.Json.Path.Parsing;

/// <summary>A cursor over the text of a query.</summary>
internal sealed class JsonPathReader(string text)
{
    public int Position { get; private set; }

    public bool IsAtEnd => Position >= text.Length;

    /// <summary>The character at the cursor, or <c>'\0'</c> at the end.</summary>
    public char Current => Peek(0);

    public char Peek(int offset) => Position + offset < text.Length ? text[Position + offset] : '\0';

    /// <summary>Up to <paramref name="length"/> characters from the cursor, fewer at the end.</summary>
    public ReadOnlySpan<char> PeekSpan(int length) => text.AsSpan(Position, Math.Min(length, text.Length - Position));

    public void Advance(int count = 1) => Position += count;

    public string Slice(int start) => text[start..Position];

    public bool TryRead(char expected)
    {
        if (Current != expected)
        {
            return false;
        }

        Position++;
        return true;
    }

    public bool TryRead(string expected)
    {
        if (!text.AsSpan(Position).StartsWith(expected, StringComparison.Ordinal))
        {
            return false;
        }

        Position += expected.Length;
        return true;
    }

    public void Expect(char expected)
    {
        if (!TryRead(expected))
        {
            throw Expected($"'{expected}'", Position);
        }
    }

    public void SkipBlanks()
    {
        while (Current is ' ' or '\t' or '\n' or '\r')
        {
            Position++;
        }
    }

    /// <summary>Reads a member or function name, which is empty when none starts at the cursor.</summary>
    public string ReadName()
    {
        var start = Position;
        while (char.IsLetter(Current) || Current == '_' || (Position > start && char.IsDigit(Current)))
        {
            Position++;
        }

        return Slice(start);
    }

    public static FormatException Expected(string what, int position) =>
        new($"The query expects {what} at {position}.");

    public static FormatException Unsupported(string what, int position) =>
        new($"The query has {what} at {position}, which is not supported.");
}
