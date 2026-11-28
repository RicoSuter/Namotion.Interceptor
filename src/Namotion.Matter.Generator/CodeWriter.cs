using System.Text;

namespace Namotion.Matter.Generator;

/// <summary>Writes indented C# with "\n" line endings.</summary>
internal sealed class CodeWriter
{
    private readonly StringBuilder _builder = new();
    private int _indent;

    public void Line(string text = "")
    {
        if (text.Length > 0)
        {
            _builder.Append(' ', _indent * 4).Append(text);
        }

        _builder.Append('\n');
    }

    public void Open()
    {
        Line("{");
        _indent++;
    }

    public void Close(string suffix = "")
    {
        _indent--;
        Line("}" + suffix);
    }

    /// <summary>Writes a one-line summary; the text is escaped for XML.</summary>
    public void Summary(string text) => Line($"/// <summary>{XmlText(text)}</summary>");

    public override string ToString() => _builder.ToString();

    /// <summary>Collapses whitespace and escapes text for an XML documentation comment.</summary>
    public static string XmlText(string text)
        => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal);

    /// <summary>Returns a C# string literal; specification names and wire names contain no characters that need escaping beyond quotes and backslashes.</summary>
    public static string Literal(string text)
        => "\"" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
}
