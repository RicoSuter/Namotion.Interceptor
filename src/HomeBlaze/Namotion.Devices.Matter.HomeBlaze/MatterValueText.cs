using System.Collections;
using System.Globalization;
using System.Text;
using Namotion.Matter;

namespace Namotion.Devices.Matter.HomeBlaze;

/// <summary>Formats a raw Matter attribute value as text in specification units, without reflection.</summary>
internal static class MatterValueText
{
    // The attributes that list attribute, command, event or cluster IDs, which Matter tools show in hex.
    private static readonly HashSet<string> IdListAttributes =
        ["AttributeList", "AcceptedCommandList", "GeneratedCommandList", "EventList", "ServerList", "ClientList"];

    /// <summary>
    /// Gets the text of a value, or null for a value that is not reported. The attribute name selects the hex format
    /// of the ID lists, such as <c>[0x0000, 0x4001]</c>.
    /// </summary>
    public static string? Format(object? value, string? attributeName = null)
    {
        if (value is null)
        {
            return null;
        }

        var text = new StringBuilder();
        if (value is IReadOnlyList<uint> ids && attributeName is not null && IdListAttributes.Contains(attributeName))
        {
            AppendIdList(text, ids);
        }
        else
        {
            Append(text, value);
        }

        return text.ToString();
    }

    private static void AppendIdList(StringBuilder text, IReadOnlyList<uint> ids)
    {
        text.Append('[');
        for (var index = 0; index < ids.Count; index++)
        {
            if (index > 0)
            {
                text.Append(", ");
            }

            text.Append("0x").Append(ids[index].ToString("X4", CultureInfo.InvariantCulture));
        }

        text.Append(']');
    }

    private static void Append(StringBuilder text, object value)
    {
        switch (value)
        {
            case string item:
                text.Append(item);
                break;
            case bool item:
                text.Append(item ? "true" : "false");
                break;
            case byte[] item:
                text.Append(Convert.ToHexString(item));
                break;
            case DateTimeOffset item:
                text.Append(item.ToString("O", CultureInfo.InvariantCulture));
                break;
            case Enum item:
                // An enum value without a name, such as one a newer specification added, shows its number alone.
                var name = item.ToString();
                var number = item.ToString("D");
                text.Append(name == number ? number : $"{name} ({number})");
                break;
            case IFormattable item:
                text.Append(item.ToString(null, CultureInfo.InvariantCulture));
                break;
            case IMatterPayload item:
                item.Write(new StructTextWriter(text));
                break;
            case IEnumerable items:
                AppendList(text, items);
                break;
            default:
                text.Append(value);
                break;
        }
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
            if (item is null)
            {
                text.Append("null");
            }
            else
            {
                Append(text, item);
            }
        }

        text.Append(']');
    }

    /// <summary>Writes a struct as <c>{name: value, ...}</c>, with the field names the server uses.</summary>
    private sealed class StructTextWriter(StringBuilder text) : IMatterValueWriter
    {
        // Whether the next value is the first one of the current struct or list, which gets no separator.
        private bool _isFirst = true;

        public void WriteNull() => WriteValue("null");

        public void WriteBoolean(bool value) => WriteValue(value ? "true" : "false");

        public void WriteInt64(long value) => WriteValue(value.ToString(CultureInfo.InvariantCulture));

        public void WriteUInt64(ulong value) => WriteValue(value.ToString(CultureInfo.InvariantCulture));

        public void WriteDouble(double value) => WriteValue(value.ToString(CultureInfo.InvariantCulture));

        public void WriteString(string value) => WriteValue(value);

        public void WriteBytes(ReadOnlySpan<byte> value) => WriteValue(Convert.ToHexString(value));

        public void WriteStartStruct() => Open('{');

        public void WriteEndStruct() => Close('}');

        public void WriteStartList() => Open('[');

        public void WriteEndList() => Close(']');

        public void WriteFieldName(uint tag, string name)
        {
            Separate();
            text.Append(name).Append(": ");

            // The value that follows belongs to this field and gets no separator.
            _isFirst = true;
        }

        private void WriteValue(string value)
        {
            Separate();
            text.Append(value);
        }

        private void Open(char bracket)
        {
            Separate();
            text.Append(bracket);
            _isFirst = true;
        }

        private void Close(char bracket)
        {
            text.Append(bracket);
            _isFirst = false;
        }

        private void Separate()
        {
            if (!_isFirst)
            {
                text.Append(", ");
            }

            _isFirst = false;
        }
    }
}
