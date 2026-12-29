using System.Globalization;
using System.Xml.Linq;

namespace Namotion.ZWave.Generator.Model;

internal static class XmlValues
{
    public static string Text(XElement element, string attribute)
        => element.Attribute(attribute)?.Value ?? throw new InvalidDataException($"<{element.Name} name=\"{element.Attribute("name")?.Value}\"> lacks the attribute '{attribute}'.");

    public static string? OptionalText(XElement element, string attribute) => element.Attribute(attribute)?.Value;

    public static int Number(XElement element, string attribute) => Parse(Text(element, attribute));

    public static int? OptionalNumber(XElement element, string attribute)
        => element.Attribute(attribute) is { } value ? Parse(value.Value) : null;

    public static byte Byte(XElement element, string attribute)
    {
        var value = Number(element, attribute);
        return value is >= 0 and <= byte.MaxValue ? (byte)value : throw new InvalidDataException($"The attribute '{attribute}' of <{element.Name}> is {value}, not a byte.");
    }

    private static int Parse(string text) => text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
        ? int.Parse(text.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture)
        : int.Parse(text, NumberStyles.Integer, CultureInfo.InvariantCulture);
}
