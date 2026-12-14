using System.Text;

namespace Namotion.Devices.Nut.Protocol;

/// <summary>
/// Splits and quotes tokens of NUT protocol lines. Tokens are separated by spaces; a token in double quotes may
/// contain spaces, and uses <c>\"</c> and <c>\\</c> as escapes.
/// </summary>
internal static class NutLineParser
{
    /// <summary>
    /// The maximum length in characters of a text value from the server that is stored or shown.
    /// </summary>
    public const int MaxTextLength = 256;

    /// <summary>
    /// Splits a line into tokens and unquotes the quoted ones. Every control character (U+0000 to U+001F and
    /// U+007F to U+009F) in the line is replaced with a space before splitting, so no token carries one.
    /// </summary>
    /// <exception cref="NutProtocolException">A quoted token is not terminated.</exception>
    public static IReadOnlyList<string> Split(string line)
    {
        if (ContainsControlCharacter(line))
        {
            line = ReplaceControlCharacters(line);
        }

        var tokens = new List<string>();
        var index = 0;
        while (index < line.Length)
        {
            if (line[index] == ' ')
            {
                index++;
            }
            else if (line[index] == '"')
            {
                index = ReadQuoted(line, index + 1, out var token);
                tokens.Add(token);
            }
            else
            {
                var end = line.IndexOf(' ', index);
                if (end < 0)
                {
                    end = line.Length;
                }

                tokens.Add(line.Substring(index, end - index));
                index = end;
            }
        }

        return tokens;
    }

    /// <summary>
    /// Wraps a value in double quotes and escapes <c>"</c> and <c>\</c>.
    /// </summary>
    /// <exception cref="ArgumentException">The value contains a control character, which would break the line framing.</exception>
    public static string Quote(string value)
    {
        if (ContainsControlCharacter(value))
        {
            throw new ArgumentException("A NUT command argument must not contain control characters.", nameof(value));
        }

        var builder = new StringBuilder(value.Length + 2);
        builder.Append('"');
        foreach (var character in value)
        {
            if (character is '"' or '\\')
            {
                builder.Append('\\');
            }

            builder.Append(character);
        }

        return builder.Append('"').ToString();
    }

    /// <summary>
    /// Cuts a text value from the server to <see cref="MaxTextLength"/> characters, without splitting a surrogate pair.
    /// </summary>
    public static string Truncate(string value)
    {
        if (value.Length <= MaxTextLength)
        {
            return value;
        }

        var length = char.IsHighSurrogate(value[MaxTextLength - 1]) ? MaxTextLength - 1 : MaxTextLength;
        return value[..length];
    }

    private static bool ContainsControlCharacter(ReadOnlySpan<char> value)
    {
        return value.IndexOfAnyInRange('\0', '\u001f') >= 0 || value.IndexOfAnyInRange('\u007f', '\u009f') >= 0;
    }

    private static string ReplaceControlCharacters(string value)
    {
        return string.Create(value.Length, value, static (span, source) =>
        {
            for (var index = 0; index < source.Length; index++)
            {
                var character = source[index];
                span[index] = character is <= '\u001f' or (>= '\u007f' and <= '\u009f') ? ' ' : character;
            }
        });
    }

    private static int ReadQuoted(string line, int index, out string token)
    {
        var builder = new StringBuilder();
        while (index < line.Length)
        {
            var character = line[index++];
            if (character == '"')
            {
                token = builder.ToString();
                return index;
            }

            if (character == '\\' && index < line.Length)
            {
                character = line[index++];
            }

            builder.Append(character);
        }

        throw new NutProtocolException("A quoted value in the NUT reply is not terminated.");
    }
}
