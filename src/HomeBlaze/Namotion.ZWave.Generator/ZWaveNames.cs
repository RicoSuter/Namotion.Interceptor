using System.Text;
using System.Text.RegularExpressions;

namespace Namotion.ZWave.Generator;

/// <summary>
/// Turns zwave.xml names into C# identifiers.
/// </summary>
internal static partial class ZWaveNames
{
    private const string CommandClassPrefix = "COMMAND_CLASS_";

    // Words with a fixed spelling that the case rules would get wrong ("ZWAVEPLUS" would become "Zwaveplus").
    private static readonly Dictionary<string, string> FixedWords = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ZWAVE"] = "ZWave",
        ["ZWAVEPLUS"] = "ZWavePlus"
    };

    /// <summary>
    /// Converts a name such as "Meter Type", "SWITCH_BINARY_REPORT" or "Off (0%)" into PascalCase ("MeterType", "SwitchBinaryReport", "Off").
    /// Parenthesized text is dropped; "ZWAVE" and "ZWAVEPLUS" in any case become "ZWave" and "ZWavePlus"; other all-uppercase and all-lowercase words are capitalized, mixed-case words keep their case except a trailing "ID".
    /// </summary>
    /// <exception cref="InvalidDataException">The name has no letters or digits outside parentheses.</exception>
    public static string ToPascalCase(string name)
    {
        var builder = new StringBuilder(name.Length);
        foreach (var word in Separators().Split(Parenthesized().Replace(name, " ")))
        {
            if (FixedWords.TryGetValue(word, out var fixedWord))
            {
                builder.Append(fixedWord);
            }
            else if (word.Length > 0)
            {
                builder.Append(char.ToUpperInvariant(word[0])).Append(NormalizeTail(word));
            }
        }

        if (builder.Length == 0)
        {
            throw new InvalidDataException($"'{name}' has no letters or digits for a C# identifier.");
        }

        return char.IsAsciiDigit(builder[0]) ? "Value" + builder : builder.ToString();
    }

    public static string CommandClassName(string xmlName)
        => ToPascalCase(xmlName.StartsWith(CommandClassPrefix, StringComparison.Ordinal) ? xmlName[CommandClassPrefix.Length..] : xmlName);

    /// <summary>
    /// Gets the record name of a command, prefixed with the command class name when the command name does not start with it.
    /// </summary>
    public static string CommandTypeName(string commandClassName, string commandXmlName)
    {
        var name = ToPascalCase(commandXmlName);
        return name.StartsWith(commandClassName, StringComparison.Ordinal) ? name : commandClassName + name;
    }

    /// <summary>
    /// Gets whether a name marks reserved bits or bytes: its PascalCase form is "Reserved" or "Res", optionally followed by digits.
    /// </summary>
    public static bool IsReserved(string xmlName) => ReservedName().IsMatch(ToPascalCase(xmlName));

    /// <summary>
    /// Gets whether a STRUCT_BYTE is named only by its position ("Properties1", "Level2"), which tells nothing about its fields.
    /// </summary>
    public static bool IsContainerName(string xmlName) => ContainerName().IsMatch(xmlName);

    private static string NormalizeTail(string word)
    {
        var tail = word[1..];
        var isSingleCase = !word.Any(char.IsAsciiLetterLower) || !word.Any(char.IsAsciiLetterUpper);
        if (isSingleCase)
        {
            return tail.ToLowerInvariant();
        }

        return tail.EndsWith("ID", StringComparison.Ordinal) ? tail[..^1] + "d" : tail;
    }

    [GeneratedRegex(@"\([^)]*\)")]
    private static partial Regex Parenthesized();

    [GeneratedRegex("[^A-Za-z0-9]+")]
    private static partial Regex Separators();

    [GeneratedRegex("^(Reserved|Res)[0-9]*$")]
    private static partial Regex ReservedName();

    [GeneratedRegex("^(Properties|Level)[0-9]*$")]
    private static partial Regex ContainerName();
}
