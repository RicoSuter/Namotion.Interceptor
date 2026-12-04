using System.Text;

namespace Namotion.ZWave.Generator;

/// <summary>
/// Writes indented C# with "\n" line endings.
/// </summary>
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

    public void Summary(string text)
    {
        Line("/// <summary>");
        Line($"/// {CSharpText.XmlText(text)}");
        Line("/// </summary>");
    }

    public override string ToString() => _builder.ToString();
}
