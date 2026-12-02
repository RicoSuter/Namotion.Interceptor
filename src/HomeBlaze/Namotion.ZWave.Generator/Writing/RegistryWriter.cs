using Namotion.ZWave.Generator.Registries;

namespace Namotion.ZWave.Generator.Writing;

/// <summary>
/// Writes the ported tables as C#.
/// </summary>
internal static class RegistryWriter
{
    public static string WriteSensorTypes(IReadOnlyList<SensorTypeEntry> entries)
        => Write("ZWaveSensorTypes", "ZWaveSensorTypeDefinition", "The Multilevel Sensor types with their scales, ported from zwave-js.", "sensor type",
            entries.Select(entry => $"new({Key(entry.Key)}, {CSharpText.Literal(entry.Label)}, {Scales(entry.Scales)}),"));

    public static string WriteMeterTypes(IReadOnlyList<MeterTypeEntry> entries)
        => Write("ZWaveMeterTypes", "ZWaveMeterTypeDefinition", "The Meter types with their scales, ported from zwave-js.", "meter type",
            entries.Select(entry => $"new({Key(entry.Key)}, {CSharpText.Literal(entry.Name)}, {Scales(entry.Scales)}),"));

    public static string WriteNotificationTypes(IReadOnlyList<NotificationTypeEntry> entries)
        => Write("ZWaveNotificationTypes", "ZWaveNotificationTypeDefinition", "The Notification types with their state variables and events, ported from zwave-js.", "notification type",
            entries.Select(entry =>
                $"new({Key(entry.Key)}, {CSharpText.Literal(entry.Name)}, [{string.Join(", ", entry.Variables.Select(Variable))}], [{string.Join(", ", entry.Events.Select(Value))}]),"));

    private static string Write(string className, string definitionType, string summary, string what, IEnumerable<string> entries)
    {
        var writer = GeneratedFile.Begin("Namotion.ZWave.CommandClasses", "System.Collections.Frozen", "System.Collections.Immutable");
        writer.Summary(summary);
        writer.Line($"public static class {className}");
        writer.Open();
        writer.Summary($"Gets every {what}, ordered by key.");
        writer.Line($"public static ImmutableArray<{definitionType}> All {{ get; }} =");
        writer.Line("[");
        foreach (var entry in entries)
        {
            writer.Line("    " + entry);
        }

        writer.Line("];");
        writer.Line();
        writer.Line($"private static readonly FrozenDictionary<byte, {definitionType}> ByKey = All.ToFrozenDictionary(definition => definition.Key);");
        writer.Line();
        writer.Summary($"Gets a {what}, or null when it is unknown.");
        writer.Line($"public static {definitionType}? Get(byte key) => ByKey.GetValueOrDefault(key);");
        writer.Close();
        return writer.ToString();
    }

    private static string Scales(IReadOnlyList<ScaleEntry> scales)
        => $"[{string.Join(", ", scales.Select(scale => $"new({Key(scale.Key)}, {CSharpText.Literal(scale.Label)}, {(scale.Unit is null ? "null" : CSharpText.Literal(scale.Unit))})"))}]";

    private static string Variable(NotificationVariableEntry variable)
        => $"new({CSharpText.Literal(variable.Name)}, {(variable.Idle ? "true" : "false")}, [{string.Join(", ", variable.States.Select(Value))}])";

    private static string Value(NotificationValueEntry value) => $"new({Key(value.Value)}, {CSharpText.Literal(value.Label)})";

    private static string Key(int key) => key is >= 0 and <= byte.MaxValue
        ? CSharpText.Hex((byte)key)
        : throw new InvalidDataException($"The table key {key} is not a byte.");
}
