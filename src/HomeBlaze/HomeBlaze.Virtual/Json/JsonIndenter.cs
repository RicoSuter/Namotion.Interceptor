using System.Text;

namespace HomeBlaze.Virtual.Json;

/// <summary>Indents JSON text for display.</summary>
internal static class JsonIndenter
{
    /// <summary>
    /// Indents the text by two spaces per level, and leaves strings, numbers and literals exactly as they are. Stops at
    /// <paramref name="maximumLength"/> characters without splitting a surrogate pair. Never throws, also for text that
    /// is not JSON.
    /// </summary>
    /// <param name="json">The JSON text.</param>
    /// <param name="maximumLength">The most characters of the result.</param>
    /// <param name="isCut">Whether the result ends before the text does.</param>
    public static string Indent(string json, int maximumLength, out bool isCut)
    {
        var writer = new Writer(Math.Min(json.Length * 2, maximumLength));
        isCut = false;
        foreach (var character in json)
        {
            if (writer.Builder.Length >= maximumLength)
            {
                isCut = true;
                break;
            }

            writer.Write(character);
        }

        var builder = writer.Builder;
        if (builder.Length > maximumLength)
        {
            isCut = true;
            builder.Length = maximumLength;
        }

        if (isCut && builder.Length > 0 && char.IsHighSurrogate(builder[^1]))
        {
            builder.Length--;
        }

        return builder.ToString();
    }

    // Writes one character after the other. The line after an opening bracket is begun with the next character, so that
    // an empty object or list stays on one line.
    private sealed class Writer(int capacity)
    {
        private const int IndentSize = 2;

        private int _depth;
        private bool _isInString;
        private bool _isEscaped;
        private bool _isOpened;

        public StringBuilder Builder { get; } = new(capacity);

        public void Write(char character)
        {
            if (_isInString)
            {
                Builder.Append(character);
                _isInString = _isEscaped || character != '"';
                _isEscaped = !_isEscaped && character == '\\';
            }
            else if (character is not (' ' or '\t' or '\r' or '\n'))
            {
                WriteStructure(character);
            }
        }

        private void WriteStructure(char character)
        {
            if (_isOpened)
            {
                _isOpened = false;
                if (character is '}' or ']')
                {
                    Builder.Append(character);
                    return;
                }

                _depth++;
                AppendLine();
            }

            switch (character)
            {
                case '{' or '[':
                    Builder.Append(character);
                    _isOpened = true;
                    break;
                case '}' or ']':
                    _depth = Math.Max(0, _depth - 1);
                    AppendLine();
                    Builder.Append(character);
                    break;
                case ',':
                    Builder.Append(character);
                    AppendLine();
                    break;
                case ':':
                    Builder.Append(": ");
                    break;
                default:
                    _isInString = character == '"';
                    Builder.Append(character);
                    break;
            }
        }

        private void AppendLine() => Builder.Append('\n').Append(' ', _depth * IndentSize);
    }
}
