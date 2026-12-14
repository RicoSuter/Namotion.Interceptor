using System.Text;

namespace Namotion.Devices.Nut.Protocol;

/// <summary>
/// Splits and quotes tokens of NUT protocol lines. Tokens are separated by spaces; a token in double quotes may
/// contain spaces, and uses <c>\"</c> and <c>\\</c> as escapes.
/// </summary>
internal static class NutLineParser
{
    /// <summary>
    /// Splits a line into tokens and unquotes the quoted ones.
    /// </summary>
    /// <exception cref="NutProtocolException">A quoted token is not terminated.</exception>
    public static IReadOnlyList<string> Split(string line)
    {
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

    /// <returns>Whether the value contains a character that <see cref="Quote"/> rejects.</returns>
    private static bool ContainsControlCharacter(string value)
    {
        return value.AsSpan().IndexOfAnyInRange('\0', '\u001f') >= 0 || value.Contains('\u007f');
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
