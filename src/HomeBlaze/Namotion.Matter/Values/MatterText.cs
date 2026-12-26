using System.Collections;
using System.Globalization;
using System.Text;

namespace Namotion.Matter.Values;

/// <summary>
/// Formats the fields of a Matter struct as culture-invariant text, such as <c>{ValveState: Open, ValveLevel: 50}</c>,
/// for the <c>ToString</c> of the generated types in <c>Namotion.Matter.Clusters</c>, without reflection.
/// </summary>
internal static class MatterText
{
    /// <summary>
    /// Appends a field as <c>name: value</c>, after <c>, </c> unless it is the struct's first field. A value shows in
    /// unscaled specification units: null as <c>null</c>, a string in quotes with <c>"</c> and <c>\</c> escaped, an enum
    /// by name or by number when unnamed, flags as <c>A, B</c> or as a number when a bit is unnamed, a time point as
    /// ISO 8601 UTC, a local time without zone, a duration in the <c>c</c> format of <see cref="TimeSpan"/>, bytes by
    /// their length only, such as <c>[16 bytes]</c>, a list as <c>[a, b]</c> and a struct through its own <c>ToString</c>.
    /// </summary>
    /// <param name="text">The text of one struct: its opening <c>{</c> and the fields appended so far.</param>
    /// <param name="name">The C# name of the field.</param>
    /// <param name="value">The value.</param>
    public static void AppendField(StringBuilder text, string name, object? value)
    {
        if (text.Length > 1)
        {
            text.Append(", ");
        }

        text.Append(name).Append(": ");
        AppendValue(text, value);
    }

    private static void AppendValue(StringBuilder text, object? value)
    {
        switch (value)
        {
            case null:
                text.Append("null");
                break;
            case string item:
                AppendString(text, item);
                break;
            case bool item:
                text.Append(item ? "true" : "false");
                break;
            case byte[] item:
                // Bytes can be a key, a passcode verifier or a credential, so their content never shows.
                text.Append(CultureInfo.InvariantCulture, $"[{item.Length} bytes]");
                break;
            case DateTimeOffset item:
                text.Append(CultureInfo.InvariantCulture, $"{item.UtcDateTime:yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'}");
                break;
            case DateTime item:
                text.Append(CultureInfo.InvariantCulture, $"{item:yyyy-MM-dd'T'HH:mm:ss.FFFFFFF}");
                break;
            case TimeSpan item:
                text.Append(CultureInfo.InvariantCulture, $"{item:c}");
                break;
            // Numbers, and enums by name, or by number for a value without a name, such as one a newer specification added.
            case IFormattable item:
                text.Append(CultureInfo.InvariantCulture, $"{item}");
                break;
            case IEnumerable items:
                AppendList(text, items);
                break;
            default:
                text.Append(value);
                break;
        }
    }

    private static void AppendString(StringBuilder text, string value)
    {
        text.Append('"');
        foreach (var character in value)
        {
            if (character is '"' or '\\')
            {
                text.Append('\\');
            }

            text.Append(character);
        }

        text.Append('"');
    }

    private static void AppendList(StringBuilder text, IEnumerable items)
    {
        text.Append('[');
        var isFirst = true;
        foreach (var item in items)
        {
            if (!isFirst)
            {
                text.Append(", ");
            }

            isFirst = false;
            AppendValue(text, item);
        }

        text.Append(']');
    }
}
