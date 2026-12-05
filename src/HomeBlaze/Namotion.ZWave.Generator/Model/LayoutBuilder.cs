using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Numerics;
using System.Xml.Linq;

namespace Namotion.ZWave.Generator.Model;

/// <summary>
/// Builds the parameters of one &lt;cmd&gt; element, or the reason why the generator cannot model them.
/// </summary>
internal static class LayoutBuilder
{
    private const int RestOfPayload = 255;

    // Inside a group, an offset of 128 or more references a parameter of the enclosing command.
    private const int OuterReferenceOffset = 128;

    /// <summary>The length, or the offset of the parameter that holds the size with its mask and shift, plus the size change.</summary>
    private readonly record struct SizeAttributes(int? Length, int? Offset, int? Mask, int Shift, int Change);

    private static readonly Dictionary<string, int> IntegerWidths = new(StringComparer.Ordinal)
    {
        ["BYTE"] = 1, ["WORD"] = 2, ["BIT_24"] = 3, ["DWORD"] = 4
    };

    /// <summary>
    /// Gets the shape of each top-level parameter, to compare the layouts of two versions: its width, or its kind with how it takes its size or count, and the inner shapes of a group.
    /// </summary>
    public static IReadOnlyList<string> GetShape(XElement command) => ParameterElements(command).Select(GetParameterShape).ToList();

    /// <summary>
    /// Gets the parameters of a command by their path (the indexes of the parameter and of its group, separated by dots).
    /// </summary>
    public static IReadOnlyDictionary<string, XElement> GetParameterElements(XElement command)
    {
        var result = new Dictionary<string, XElement>(StringComparer.Ordinal);
        AddParameterElements(command, "", result);
        return result;
    }

    /// <summary>Gets the fields of a STRUCT_BYTE parameter element.</summary>
    /// <exception cref="InvalidDataException">Two fields share a bit.</exception>
    public static List<FieldModel> BuildFields(XElement element)
    {
        var fields = element.Elements().Select(BuildField).ToList();
        if (fields.Sum(field => BitOperations.PopCount(field.Mask)) != BitOperations.PopCount((uint)fields.Aggregate(0, (bits, field) => bits | field.Mask)))
        {
            throw new InvalidDataException($"The fields of '{XmlValues.Text(element, "name")}' overlap.");
        }

        return fields;
    }

    /// <summary>
    /// Gets the offset of the parameter that holds a parameter's size or count and the mask of the size, or null when the
    /// size does not come from another parameter.
    /// </summary>
    public static (int Offset, int Mask)? GetSizeReference(XElement element)
    {
        var size = element.Name == "variant_group"
            ? element
            : XmlValues.OptionalText(element, "type") switch
            {
                "VARIANT" => element.Element("variant"),
                "BITMASK" => element.Element("bitmask"),
                _ => null
            };
        return size is not null && ReadSize(size) is { Length: null, Offset: { } offset and not RestOfPayload, Mask: { } mask }
            ? (offset, mask)
            : null;
    }

    /// <summary>
    /// Reads the size attributes of a &lt;variant_group&gt;, &lt;variant&gt;, &lt;bitmask&gt; or &lt;arrayattrib&gt;
    /// element, whose names differ between the elements.
    /// </summary>
    private static SizeAttributes ReadSize(XElement size) => size.Name.LocalName switch
    {
        "variant_group" => new SizeAttributes(null, XmlValues.OptionalNumber(size, "paramOffs"), XmlValues.OptionalNumber(size, "sizemask"), XmlValues.OptionalNumber(size, "sizeoffs") ?? 0, 0),
        "variant" => new SizeAttributes(null, XmlValues.OptionalNumber(size, "paramoffs"), XmlValues.OptionalNumber(size, "sizemask"), XmlValues.OptionalNumber(size, "sizeoffs") ?? 0, XmlValues.OptionalNumber(size, "sizechange") ?? 0),
        "bitmask" => new SizeAttributes(XmlValues.OptionalNumber(size, "len"), XmlValues.OptionalNumber(size, "paramoffs"), XmlValues.OptionalNumber(size, "lenmask"), XmlValues.OptionalNumber(size, "lenoffs") ?? 0, 0),
        "arrayattrib" => new SizeAttributes(XmlValues.OptionalNumber(size, "len"), null, null, 0, 0),
        var other => throw new InvalidOperationException($"<{other}> has no size attributes.")
    };

    private static void AddParameterElements(XElement parent, string prefix, Dictionary<string, XElement> result)
    {
        var index = 0;
        foreach (var element in ParameterElements(parent))
        {
            var path = prefix + index.ToString(CultureInfo.InvariantCulture);
            result[path] = element;
            if (element.Name == "variant_group")
            {
                AddParameterElements(element, path + ".", result);
            }

            index++;
        }
    }

    public static bool TryBuild(XElement command, out IReadOnlyList<ParameterModel> parameters, [NotNullWhen(false)] out string? reason)
    {
        parameters = [];
        if (command.Attribute("cmd_mask") is not null)
        {
            reason = "The command byte carries data (cmd_mask).";
            return false;
        }

        if (command.Descendants("paramdescloc").Any())
        {
            reason = "Parameter descriptions are located in other parameters (paramdescloc).";
            return false;
        }

        return TryBuildParameters(command, isGroup: false, out parameters, out reason);
    }

    private static IEnumerable<XElement> ParameterElements(XElement parent)
        => parent.Elements().Where(element => element.Name == "param" || element.Name == "variant_group");

    // Two versions decode alike only when every parameter has the same width and takes its size or count the same way.
    private static string GetParameterShape(XElement element) => element.Name == "variant_group"
        ? $"GROUP{GetSizeShape(element)}({string.Join(",", ParameterElements(element).Select(GetParameterShape))})"
        : GetTypedParameterShape(element);

    private static string GetTypedParameterShape(XElement element)
    {
        var type = XmlValues.Text(element, "type");
        if (IntegerWidths.TryGetValue(type, out var width))
        {
            return width.ToString(CultureInfo.InvariantCulture);
        }

        return type switch
        {
            "CONST" or "STRUCT_BYTE" => "1",
            "ARRAY" => "ARRAY" + GetSizeShape(element.Element("arrayattrib")),
            "VARIANT" => "VARIANT" + GetSizeShape(element.Element("variant")),
            "BITMASK" => "BITMASK" + GetSizeShape(element.Element("bitmask")),
            _ => type
        };
    }

    private static string GetSizeShape(XElement? element)
    {
        if (element is null)
        {
            return "@?";
        }

        var size = ReadSize(element);
        if (size.Length is { } length)
        {
            return "@len" + length.ToString(CultureInfo.InvariantCulture);
        }

        return size.Offset switch
        {
            null => "@?",
            RestOfPayload => "@rest",
            var offset => "@" + offset.Value.ToString(CultureInfo.InvariantCulture)
        };
    }

    private static bool TryBuildParameters(XElement parent, bool isGroup, out IReadOnlyList<ParameterModel> parameters, [NotNullWhen(false)] out string? reason)
    {
        var result = new List<ParameterModel>();
        parameters = result;
        foreach (var element in ParameterElements(parent))
        {
            // Sizes and conditions name a parameter by its offset, which the model looks up by key.
            var key = XmlValues.Number(element, "key");
            if (key != result.Count)
            {
                throw new InvalidDataException($"Parameter '{XmlValues.Text(element, "name")}' has the key {key}, but is at index {result.Count} of '{XmlValues.Text(parent, "name")}'.");
            }

            if (!TryBuildParameter(element, key, isGroup, out var parameter, out reason))
            {
                return false;
            }

            result.Add(parameter);
        }

        reason = null;
        return true;
    }

    private static bool TryBuildParameter(XElement element, int key, bool isGroup, [NotNullWhen(true)] out ParameterModel? parameter, [NotNullWhen(false)] out string? reason)
    {
        var name = XmlValues.Text(element, "name");
        if (element.Name == "variant_group")
        {
            return TryBuildGroup(element, key, name, isGroup, out parameter, out reason);
        }

        if (!TryBuildTypedParameter(element, key, name, out parameter, out reason))
        {
            return false;
        }

        parameter = parameter with { Reference = GetReference(element) };

        if (XmlValues.OptionalNumber(element, "optionaloffs") is { } conditionKey)
        {
            parameter = parameter with { Condition = new PresenceCondition(conditionKey, XmlValues.Byte(element, "optionalmask")) };
        }

        return true;
    }

    private static bool TryBuildTypedParameter(XElement element, int key, string name, [NotNullWhen(true)] out ParameterModel? parameter, [NotNullWhen(false)] out string? reason)
    {
        parameter = null;
        reason = null;
        var type = XmlValues.Text(element, "type");
        if (IntegerWidths.TryGetValue(type, out var width))
        {
            parameter = new IntegerParameter(key, name, width, []);
            return true;
        }

        switch (type)
        {
            case "CONST":
                var values = element.Elements("const").Select(value => new NamedValue(XmlValues.Text(value, "flagname"), XmlValues.Byte(value, "flagmask"))).ToList();
                parameter = new IntegerParameter(key, name, 1, values);
                return true;
            case "STRUCT_BYTE":
                parameter = new StructByteParameter(key, name, BuildFields(element));
                return true;
            case "VARIANT":
                return TryBuildBytes(key, name, GetVariantSize(element, name), out parameter, out reason);
            case "ARRAY":
                return TryBuildBytes(key, name, GetArraySize(element, name), out parameter, out reason);
            case "BITMASK":
                return TryBuildBytes(key, name, GetBitMaskSize(element, name), out parameter, out reason);
            case "MARKER" or "MULTI_ARRAY":
                reason = $"Parameter '{name}' has the unsupported type {type}.";
                return false;
            default:
                throw new InvalidDataException($"Parameter '{name}' has the unknown type {type}.");
        }
    }

    private static ParameterReference GetReference(XElement element) => XmlValues.OptionalText(element, "encaptype") switch
    {
        "CMD_CLASS_REF" => ParameterReference.CommandClass,
        "CMD_REF" => ParameterReference.Command,
        "CMD_DATA" => ParameterReference.CommandData,
        "CMD_ENCAP" => ParameterReference.EncapsulatedCommand,
        _ => ParameterReference.None
    };

    private static bool TryBuildBytes(int key, string name, (SizeSource? Size, string? Reason) size, [NotNullWhen(true)] out ParameterModel? parameter, [NotNullWhen(false)] out string? reason)
    {
        parameter = size.Size is { } source ? new BytesParameter(key, name, source) : null;
        reason = size.Reason;
        return parameter is not null;
    }

    private static FieldModel BuildField(XElement field)
    {
        var isFlag = field.Name == "bitflag";
        var mask = XmlValues.Byte(field, isFlag ? "flagmask" : "fieldmask");
        var name = XmlValues.Text(field, isFlag ? "flagname" : "fieldname");
        if (mask == 0 || (isFlag && BitOperations.PopCount(mask) != 1))
        {
            throw new InvalidDataException($"Field '{name}' has the invalid mask 0x{mask:X2}.");
        }

        var shift = GetShift(field, name, mask);
        return field.Name.LocalName switch
        {
            "bitflag" => new FieldModel(name, FieldKind.Flag, mask, shift, []),
            "bitfield" => new FieldModel(name, FieldKind.Bits, mask, shift, []),
            "fieldenum" => BuildEnumField(field, name, mask, shift),
            var other => throw new InvalidDataException($"Field '{name}' is an unknown <{other}>.")
        };
    }

    // A value with a key, such as Monday 0x01 of Clock, has its key as its value; the values before it are reserved gaps.
    private static FieldModel BuildEnumField(XElement field, string name, byte mask, int shift)
    {
        var values = new List<string>();
        var gaps = new List<byte>();
        foreach (var value in field.Elements("fieldenum"))
        {
            var key = value.Attribute("key") is null ? values.Count : XmlValues.Byte(value, "key");
            if (key < values.Count)
            {
                throw new InvalidDataException($"Field '{name}' has the value key 0x{key:X2} after an equal or higher one.");
            }

            if (key > mask >> shift)
            {
                throw new InvalidDataException($"Field '{name}' has the value key 0x{key:X2}, which does not fit its mask 0x{mask:X2}.");
            }

            while (values.Count < key)
            {
                gaps.Add((byte)values.Count);
                values.Add("Reserved");
            }

            values.Add(XmlValues.Text(value, "value"));
        }

        return new FieldModel(name, FieldKind.Enum, mask, shift, values) { EnumGaps = gaps };
    }

    private static int GetShift(XElement field, string name, byte mask)
    {
        var shift = BitOperations.TrailingZeroCount(mask);
        if (XmlValues.OptionalNumber(field, "shifter") is { } shifter && shifter != shift)
        {
            throw new InvalidDataException($"Field '{name}' has the shifter {shifter}, but its mask 0x{mask:X2} starts at bit {shift}.");
        }

        return shift;
    }

    private static (SizeSource?, string?) GetVariantSize(XElement element, string name)
    {
        var variant = element.Element("variant") ?? throw new InvalidDataException($"VARIANT parameter '{name}' has no <variant>.");
        return CreateSize(ReadSize(variant), name);
    }

    private static (SizeSource?, string?) GetArraySize(XElement element, string name)
        => element.Element("arrayattrib") is { } attribute
            ? (new FixedSize(ReadSize(attribute).Length ?? throw new InvalidDataException($"ARRAY parameter '{name}' has no len.")), null)
            : (null, $"ARRAY parameter '{name}' has no length.");

    private static (SizeSource?, string?) GetBitMaskSize(XElement element, string name)
    {
        var bitMask = element.Element("bitmask") ?? throw new InvalidDataException($"BITMASK parameter '{name}' has no <bitmask>.");
        var size = ReadSize(bitMask);
        return size.Length is { } length ? (new FixedSize(length), null) : CreateSize(size, name);
    }

    private static (SizeSource?, string?) CreateSize(SizeAttributes size, string name)
    {
        var offset = size.Offset ?? throw new InvalidDataException($"The size of '{name}' has no parameter offset.");
        if (offset == RestOfPayload)
        {
            return (new RestSize(size.Change), null);
        }

        if (offset >= OuterReferenceOffset)
        {
            return (null, $"The size of '{name}' references a parameter outside its group.");
        }

        var mask = size.Mask ?? throw new InvalidDataException($"The size of '{name}' has no size mask.");
        return mask switch
        {
            > byte.MaxValue => (null, $"The size of '{name}' has a size mask wider than a byte."),
            > 0 => (new ReferencedSize(offset, (byte)mask, size.Shift, size.Change), null),
            _ => (null, $"The size of '{name}' has no mask.")
        };
    }

    private static bool TryBuildGroup(XElement element, int key, string name, bool isGroup, [NotNullWhen(true)] out ParameterModel? parameter, [NotNullWhen(false)] out string? reason)
    {
        parameter = null;
        if (isGroup)
        {
            reason = $"Group '{name}' is nested in another group.";
            return false;
        }

        if (element.Attribute("optionalmask") is not null || element.Attribute("moretofollowmask") is not null)
        {
            reason = $"Group '{name}' is optional or chained (optionalmask, moretofollowmask).";
            return false;
        }

        var (count, countReason) = CreateSize(ReadSize(element), name);
        if (count is null)
        {
            reason = countReason!;
            return false;
        }

        if (!TryBuildParameters(element, isGroup: true, out var inner, out reason))
        {
            return false;
        }

        parameter = new GroupParameter(key, name, count, inner);
        return true;
    }
}
