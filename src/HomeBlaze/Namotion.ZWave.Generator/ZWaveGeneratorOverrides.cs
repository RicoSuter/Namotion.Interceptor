using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Namotion.ZWave.Generator;

/// <summary>
/// Generation choices that zwave.xml cannot express: excluded command classes, opaque commands, conditional parameters,
/// the command classes and reports that carry no values, corrected keys of value reports and named values of byte parameters.
/// </summary>
internal sealed class ZWaveGeneratorOverrides
{
    [JsonPropertyName("excludedCommandClasses")]
    public IReadOnlyList<string> ExcludedCommandClasses { get; init; } = [];

    [JsonPropertyName("opaqueCommands")]
    public IReadOnlyList<OpaqueCommandOverride> OpaqueCommands { get; init; } = [];

    [JsonPropertyName("conditionalParameters")]
    public IReadOnlyList<ConditionalParameterOverride> ConditionalParameters { get; init; } = [];

    [JsonPropertyName("valueReportExcludedCommandClasses")]
    public IReadOnlyList<string> ValueReportExcludedCommandClasses { get; init; } = [];

    [JsonPropertyName("valueReportKeys")]
    public IReadOnlyList<ValueReportKeysOverride> ValueReportKeys { get; init; } = [];

    [JsonPropertyName("valueReportExcludedCommands")]
    public IReadOnlyList<ValueReportExcludedCommandOverride> ValueReportExcludedCommands { get; init; } = [];

    [JsonPropertyName("namedValues")]
    public IReadOnlyList<NamedValuesOverride> NamedValues { get; init; } = [];

    public static ZWaveGeneratorOverrides Load()
    {
        using var stream = typeof(ZWaveGeneratorOverrides).Assembly.GetManifestResourceStream("ZWave/overrides.json")
            ?? throw new InvalidOperationException("The embedded overrides.json is missing.");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd());
    }

    /// <exception cref="InvalidDataException">
    /// The JSON is invalid, has an unknown key, a null list or entry, empty value report keys, or named values that are empty
    /// or more than a byte holds.
    /// </exception>
    public static ZWaveGeneratorOverrides Parse(string json)
    {
        ZWaveGeneratorOverrides? overrides;
        try
        {
            overrides = JsonSerializer.Deserialize(json, ZWaveGeneratorJsonContext.Default.ZWaveGeneratorOverrides);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"overrides.json is invalid: {exception.Message}", exception);
        }

        if (overrides is null)
        {
            throw new InvalidDataException("overrides.json is empty.");
        }

        ThrowIfMissingOrNull(overrides.ExcludedCommandClasses, "excludedCommandClasses");
        ThrowIfMissingOrNull(overrides.OpaqueCommands, "opaqueCommands");
        ThrowIfMissingOrNull(overrides.ConditionalParameters, "conditionalParameters");
        ThrowIfMissingOrNull(overrides.ValueReportExcludedCommandClasses, "valueReportExcludedCommandClasses");
        ThrowIfMissingOrNull(overrides.ValueReportKeys, "valueReportKeys");
        foreach (var entry in overrides.ValueReportKeys)
        {
            ThrowIfMissingOrNull(entry.Keys, $"keys of {entry.CommandClass} {entry.Command}");
            if (entry.Keys.Count == 0)
            {
                throw new InvalidDataException($"The list 'keys of {entry.CommandClass} {entry.Command}' in overrides.json is empty.");
            }
        }

        ThrowIfMissingOrNull(overrides.ValueReportExcludedCommands, "valueReportExcludedCommands");
        ThrowIfMissingOrNull(overrides.NamedValues, "namedValues");
        foreach (var entry in overrides.NamedValues)
        {
            ThrowIfMissingOrNull(entry.Values, $"values of {entry.CommandClass} '{entry.Parameter}'");
            if (entry.Values.Count is 0 or > byte.MaxValue + 1)
            {
                throw new InvalidDataException($"The list 'values of {entry.CommandClass} '{entry.Parameter}'' in overrides.json must have 1 to 256 values.");
            }
        }

        return overrides;
    }

    // The source-generated deserializer sets an absent init-only list to null, and RespectNullableAnnotations does not check list elements.
    private static void ThrowIfMissingOrNull<T>(IReadOnlyList<T>? list, string name)
    {
        if (list is null || list.Any(entry => entry is null))
        {
            throw new InvalidDataException($"The list '{name}' in overrides.json is missing or has a null entry.");
        }
    }
}

/// <summary>
/// A command generated with its raw payload, for a layout the generator would otherwise model wrongly.
/// </summary>
internal sealed class OpaqueCommandOverride
{
    [JsonPropertyName("commandClass")]
    public required string CommandClass { get; init; }

    [JsonPropertyName("command")]
    public required string Command { get; init; }

    [JsonPropertyName("reason")]
    public required string Reason { get; init; }
}

/// <summary>
/// A parameter that is present only when <c>(WhenParameter &amp; Mask) != 0</c>, which zwave.xml does not mark. The mask is
/// the mask of a flag of <c>WhenParameter</c>, or 0xFF when <c>WhenParameter</c> is an integer.
/// </summary>
internal sealed class ConditionalParameterOverride
{
    [JsonPropertyName("commandClass")]
    public required string CommandClass { get; init; }

    [JsonPropertyName("command")]
    public required string Command { get; init; }

    [JsonPropertyName("parameter")]
    public required string Parameter { get; init; }

    [JsonPropertyName("whenParameter")]
    public required string WhenParameter { get; init; }

    [JsonPropertyName("mask")]
    public required string Mask { get; init; }

    /// <exception cref="InvalidDataException">The mask is not a nonzero hexadecimal byte.</exception>
    public byte ParseMask()
        => Mask.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
           && byte.TryParse(Mask.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var mask)
           && mask != 0
            ? mask
            : throw new InvalidDataException($"The mask '{Mask}' of {CommandClass} {Command} '{Parameter}' in overrides.json must be a nonzero hexadecimal byte such as 0x80.");
}

/// <summary>
/// The keys of a value report where the rule of the matching Get gives the wrong ones: the zwave.xml labels of its values
/// that identify the instance the other values belong to.
/// </summary>
internal sealed class ValueReportKeysOverride
{
    [JsonPropertyName("commandClass")]
    public required string CommandClass { get; init; }

    [JsonPropertyName("command")]
    public required string Command { get; init; }

    [JsonPropertyName("keys")]
    public required IReadOnlyList<string> Keys { get; init; }
}

/// <summary>A report that carries no values although its command class does.</summary>
internal sealed class ValueReportExcludedCommandOverride
{
    [JsonPropertyName("commandClass")]
    public required string CommandClass { get; init; }

    [JsonPropertyName("command")]
    public required string Command { get; init; }
}

/// <summary>
/// The names of the values of the byte parameters of a name in every command of a command class, which zwave.xml gives
/// no named values: the value of each name is its index.
/// </summary>
internal sealed class NamedValuesOverride
{
    [JsonPropertyName("commandClass")]
    public required string CommandClass { get; init; }

    [JsonPropertyName("parameter")]
    public required string Parameter { get; init; }

    [JsonPropertyName("values")]
    public required IReadOnlyList<string> Values { get; init; }
}

[JsonSourceGenerationOptions(AllowTrailingCommas = true, ReadCommentHandling = JsonCommentHandling.Skip, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, RespectNullableAnnotations = true)]
[JsonSerializable(typeof(ZWaveGeneratorOverrides))]
internal sealed partial class ZWaveGeneratorJsonContext : JsonSerializerContext;
