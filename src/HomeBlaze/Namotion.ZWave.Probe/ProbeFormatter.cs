using System.Globalization;
using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave.Probe;

/// <summary>Formats nodes and commands for the probe's output.</summary>
internal static class ProbeFormatter
{
    public static string DescribeProtocolInfo(ZWaveProtocolInfo info) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"basic 0x{info.BasicDeviceClass:X2}, generic 0x{info.GenericDeviceClass:X2}, specific 0x{info.SpecificDeviceClass:X2}, {DescribeListening(info)}{(info.IsRouting ? ", routing" : "")}{(info.IsController ? ", controller" : "")}{(info.SupportsSecurity ? ", security" : "")}, protocol version {info.ProtocolVersion}");

    /// <summary>The command's type, its bytes and, where one exists, its value, such as "SwitchBinaryReport [2503FF] on".</summary>
    public static string DescribeCommand(IZWaveCommand command)
    {
        var value = DescribeValue(command);
        return $"{command.GetType().Name} [{Encode(command)}]{(value is null ? "" : $" {value}")}";
    }

    /// <summary>Like <see cref="DescribeCommand"/>, with every field of the command.</summary>
    public static string DescribeCommandWithFields(IZWaveCommand command)
    {
        var value = DescribeValue(command);
        return $"{command} [{Encode(command)}]{(value is null ? "" : $" => {value}")}";
    }

    public static string DescribeCommandClasses(IReadOnlyDictionary<ZWaveCommandClassId, byte> commandClasses) =>
        commandClasses.Count == 0
            ? "none"
            : string.Join(", ", commandClasses.OrderBy(entry => entry.Key).Select(entry => $"{entry.Key} v{entry.Value}"));

    private static string DescribeListening(ZWaveProtocolInfo info) => info switch
    {
        { IsListening: true } => "listening",
        { IsFrequentListening: true } => "frequently listening",
        _ => "sleeping"
    };

    // Every decoded command encodes in its latest version; an unknown command encodes its payload unchanged.
    private static string Encode(IZWaveCommand command) =>
        Convert.ToHexString(command.Encode(Math.Max((byte)1, ZWaveCommandClasses.GetLatestVersion(command.CommandClass))));

    private static string? DescribeValue(IZWaveCommand command) => DescribeState(command) ?? DescribeMeasurement(command) ?? DescribeCapability(command);

    private static string? DescribeState(IZWaveCommand command) => command switch
    {
        SwitchBinaryReport report => DescribeFlag(report.IsOn, "on", "off"),
        SensorBinaryReport report => DescribeFlag(report.IsDetected, "detected", "idle"),
        SwitchMultilevelReport report => DescribeLevel(report.CurrentLevel),
        BasicReport report => DescribeLevel(report.CurrentLevel),
        BatteryReport report => report.IsLow ? "battery low" : $"battery {report.Level} %",
        _ => null
    };

    private static string? DescribeMeasurement(IZWaveCommand command) => command switch
    {
        MeterReport report => DescribeReading(report.MeterType.ToString(), report.Value, report.ScaleDefinition, report.Scale),
        SensorMultilevelReport report => DescribeReading(report.SensorType.ToString(), report.Value, report.ScaleDefinition, report.Scale),
        NotificationReport report => DescribeNotification(report),
        CentralSceneNotification notification => $"scene {notification.SceneNumber} {notification.KeyAttributes}",
        _ => null
    };

    private static string? DescribeCapability(IZWaveCommand command) => command switch
    {
        ManufacturerSpecificReport report => $"manufacturer 0x{report.ManufacturerId:X4}, product type 0x{report.ProductTypeId:X4}, product 0x{report.ProductId:X4}",
        VersionReport report => $"library type {report.ZWaveLibraryType}, protocol {report.ZWaveProtocolVersion}.{report.ZWaveProtocolSubVersion}, firmware {report.Firmware0Version}.{report.Firmware0SubVersion}",
        MeterSupportedReport report => $"{report.MeterType} scales {string.Join(", ", report.GetSupportedScales().Select(scale => DescribeMeterScale(report.MeterType, scale)))}",
        SensorMultilevelSupportedSensorReport report => $"sensor types {string.Join(", ", report.GetSupportedSensorTypes())}",
        NotificationSupportedReport report => $"notification types {string.Join(", ", report.GetSupportedNotificationTypes())}",
        _ => null
    };

    private static string DescribeFlag(bool? value, string whenTrue, string whenFalse) => value switch
    {
        true => whenTrue,
        false => whenFalse,
        null => "unknown"
    };

    private static string DescribeReading(string type, decimal? value, ZWaveScale? scale, int scaleKey) =>
        string.Create(CultureInfo.InvariantCulture, $"{type} {value?.ToString(CultureInfo.InvariantCulture) ?? "unknown"} {scale?.Unit ?? scale?.Label ?? $"(scale {scaleKey})"}");

    private static string? DescribeNotification(NotificationReport report) => report.EventDefinition?.Label ?? (report.IsIdle ? "idle" : null);

    private static string DescribeLevel(byte? level) => level is { } value ? $"level {value}" : "unknown level";

    private static string DescribeMeterScale(MeterType meterType, int scale) =>
        ZWaveMeterTypes.Get((byte)meterType)?.GetScale(scale) is { } definition ? definition.Unit ?? definition.Label : scale.ToString(CultureInfo.InvariantCulture);
}
