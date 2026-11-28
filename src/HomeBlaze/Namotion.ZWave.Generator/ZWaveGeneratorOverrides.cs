using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Namotion.ZWave.Generator;

/// <summary>
/// Generation choices that zwave.xml cannot express: excluded command classes, opaque commands and conditional parameters.
/// </summary>
internal sealed class ZWaveGeneratorOverrides
{
    [JsonPropertyName("excludedCommandClasses")]
    public IReadOnlyList<string> ExcludedCommandClasses { get; init; } = [];

    [JsonPropertyName("opaqueCommands")]
    public IReadOnlyList<OpaqueCommandOverride> OpaqueCommands { get; init; } = [];

    [JsonPropertyName("conditionalParameters")]
    public IReadOnlyList<ConditionalParameterOverride> ConditionalParameters { get; init; } = [];

    public static ZWaveGeneratorOverrides Load()
    {
        using var stream = typeof(ZWaveGeneratorOverrides).Assembly.GetManifestResourceStream("ZWave/overrides.json")
            ?? throw new InvalidOperationException("The embedded overrides.json is missing.");
        return JsonSerializer.Deserialize(stream, ZWaveGeneratorJsonContext.Default.ZWaveGeneratorOverrides)
            ?? throw new InvalidDataException("overrides.json is empty.");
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
/// A parameter that is present only when <c>(WhenParameter &amp; Mask) != 0</c>, which zwave.xml does not mark.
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

    public byte ParseMask() => Mask.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
        ? byte.Parse(Mask.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture)
        : throw new InvalidDataException($"The mask '{Mask}' in overrides.json must be a hexadecimal byte such as 0x80.");
}

[JsonSourceGenerationOptions(AllowTrailingCommas = true, ReadCommentHandling = JsonCommentHandling.Skip)]
[JsonSerializable(typeof(ZWaveGeneratorOverrides))]
internal sealed partial class ZWaveGeneratorJsonContext : JsonSerializerContext;
