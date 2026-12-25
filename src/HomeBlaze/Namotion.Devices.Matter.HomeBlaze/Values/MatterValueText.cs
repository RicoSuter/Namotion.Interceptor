using System.Collections;
using System.Globalization;
using System.Text;
using HomeBlaze.Components.Abstractions.TimeZones;
using Namotion.Matter;
using Namotion.Matter.Values;

namespace Namotion.Devices.Matter.HomeBlaze.Values;

/// <summary>Formats a raw Matter attribute value as text in specification units, without reflection.</summary>
internal static class MatterValueText
{
    // The attributes of IDs that Matter tools show in hex: the lists of attribute, command, event or cluster IDs, and
    // the vendor and product IDs.
    private static readonly HashSet<string> HexAttributes =
        ["AttributeList", "AcceptedCommandList", "GeneratedCommandList", "EventList", "ServerList", "ClientList", "VendorId", "ProductId"];

    /// <summary>
    /// Gets the text of a value, or null for a value that is not reported: a time in the viewer's time zone, a local
    /// time of the node as it is, and a duration as <c>00:05:00</c>. The attribute name selects the hex format of the IDs,
    /// such as <c>[0x0000, 0x4001]</c> or <c>0xFFF1</c>. A struct shows its fields as the server sends them, times and
    /// durations as wire numbers, and leaves out its absent fields.
    /// </summary>
    public static string? Format(object? value, string? attributeName, ITimeZoneDisplay timeZone)
    {
        if (value is null)
        {
            return null;
        }

        var text = new StringBuilder();
        Append(text, value, attributeName is not null && HexAttributes.Contains(attributeName), timeZone);
        return text.ToString();
    }

    private static void Append(StringBuilder text, object value, bool isHex, ITimeZoneDisplay timeZone)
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
                text.Append(timeZone.Format(item));
                break;
            case DateTime item:
                // A local time of the node's wall clock, which has no offset and no zone to convert from.
                text.Append(item.ToString("yyyy-MM-dd HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture));
                break;
            case TimeSpan item:
                // The form the operation dialog accepts, such as 00:05:00 or 1.02:00:00.
                text.Append(item.ToString("c", CultureInfo.InvariantCulture));
                break;
            case Enum item:
                // An enum value without a name, such as one a newer specification added, shows its number alone.
                var name = item.ToString();
                var number = item.ToString("D");
                text.Append(name == number ? number : $"{name} ({number})");
                break;
            case IFormattable item when isHex && item is byte or ushort or uint or ulong:
                text.Append("0x").Append(item.ToString("X4", CultureInfo.InvariantCulture));
                break;
            case IFormattable item:
                text.Append(item.ToString(null, CultureInfo.InvariantCulture));
                break;
            case IMatterPayload item:
                item.Write(new StructTextWriter(text));
                break;
            case IEnumerable items:
                AppendList(text, items, isHex, timeZone);
                break;
            default:
                text.Append(value);
                break;
        }
    }

    private static void AppendList(StringBuilder text, IEnumerable items, bool isHex, ITimeZoneDisplay timeZone)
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
                Append(text, item, isHex, timeZone);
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
