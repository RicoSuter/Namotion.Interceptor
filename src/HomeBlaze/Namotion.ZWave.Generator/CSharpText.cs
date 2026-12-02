using System.Globalization;
using System.Text;

namespace Namotion.ZWave.Generator;

internal static class CSharpText
{
    /// <summary>
    /// Collapses whitespace and escapes text for an XML documentation comment.
    /// </summary>
    public static string XmlText(string text)
        => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal);

    /// <summary>
    /// Returns a regular string literal of <paramref name="text"/>.
    /// </summary>
    public static string Literal(string text)
    {
        var builder = new StringBuilder(text.Length + 2).Append('"');
        foreach (var character in text)
        {
            builder.Append(Escape(character));
        }

        return builder.Append('"').ToString();
    }

    public static string Hex(byte value) => "0x" + value.ToString("X2", CultureInfo.InvariantCulture);

    public static string Integer(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Escape(char character) => character switch
    {
        '\\' => "\\\\",
        '"' => "\\\"",
        '\n' => "\\n",
        '\r' => "\\r",
        '\t' => "\\t",
        _ when char.IsControl(character) || character is '\u2028' or '\u2029' => "\\u" + ((int)character).ToString("X4", CultureInfo.InvariantCulture),
        _ => character.ToString()
    };
}
