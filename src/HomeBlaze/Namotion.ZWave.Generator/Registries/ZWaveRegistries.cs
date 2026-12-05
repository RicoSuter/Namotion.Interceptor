using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Namotion.ZWave.Generator.Registries;

internal sealed record ScaleEntry(int Key, string Label, string? Unit);

internal sealed record SensorTypeEntry(int Key, string Label, IReadOnlyList<ScaleEntry> Scales);

internal sealed record MeterTypeEntry(int Key, string Name, IReadOnlyList<ScaleEntry> Scales);

internal sealed record NotificationValueEntry(int Value, string Label);

internal sealed record NotificationVariableEntry(string Name, bool Idle, IReadOnlyList<NotificationValueEntry> States);

internal sealed record NotificationTypeEntry(int Key, string Name, IReadOnlyList<NotificationVariableEntry> Variables, IReadOnlyList<NotificationValueEntry> Events);

/// <summary>
/// The tables ported from zwave-js (Definitions/Registries).
/// </summary>
internal sealed record ZWaveRegistries(IReadOnlyList<SensorTypeEntry> SensorTypes, IReadOnlyList<MeterTypeEntry> MeterTypes, IReadOnlyList<NotificationTypeEntry> NotificationTypes)
{
    public static ZWaveRegistries Load() => new(
        Load("sensor-types.json", ZWaveRegistryJsonContext.Default.ListSensorTypeEntry),
        Load("meter-types.json", ZWaveRegistryJsonContext.Default.ListMeterTypeEntry),
        Load("notification-types.json", ZWaveRegistryJsonContext.Default.ListNotificationTypeEntry));

    private static List<T> Load<T>(string fileName, JsonTypeInfo<List<T>> typeInfo)
    {
        using var stream = typeof(ZWaveRegistries).Assembly.GetManifestResourceStream($"ZWave/Registries/{fileName}")
            ?? throw new InvalidOperationException($"The embedded {fileName} is missing.");
        return JsonSerializer.Deserialize(stream, typeInfo) ?? throw new InvalidDataException($"{fileName} is empty.");
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(List<SensorTypeEntry>))]
[JsonSerializable(typeof(List<MeterTypeEntry>))]
[JsonSerializable(typeof(List<NotificationTypeEntry>))]
internal sealed partial class ZWaveRegistryJsonContext : JsonSerializerContext;
