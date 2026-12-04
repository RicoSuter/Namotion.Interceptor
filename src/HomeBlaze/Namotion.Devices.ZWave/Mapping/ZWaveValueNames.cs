using System.Collections.Immutable;
using System.Globalization;
using Namotion.ZWave.CommandClasses;

namespace Namotion.Devices.ZWave.Mapping;

/// <summary>Names and labels the <see cref="ZWaveValue"/> entries of report values without a typed mapping.</summary>
internal static class ZWaveValueNames
{
    /// <summary>
    /// Gets the stable name of a report's instance: the report's id, then the text id or number of each key, such as
    /// "ThermostatSetpoint-Heating1".
    /// </summary>
    public static string GetReportName(string reportId, ImmutableArray<ZWaveReportValue> values)
    {
        var name = reportId;
        foreach (var value in values)
        {
            if (!value.IsKey)
            {
                continue;
            }

            if (value.TextId is { } textId)
            {
                name = $"{name}-{textId}";
            }
            else if (value.Number is { } number)
            {
                name = string.Create(CultureInfo.InvariantCulture, $"{name}-{number}");
            }
        }

        return name;
    }

    /// <summary>
    /// Gets the stable name of a value: the report name, the value's id and, for a decimal with a scale, "Scale{n}", such as
    /// "ThermostatSetpoint-Heating1-Value-Scale0".
    /// </summary>
    public static string GetValueName(string reportName, ZWaveReportValue value)
        => value.Scale is { } scale ? string.Create(CultureInfo.InvariantCulture, $"{reportName}-{value.Id}-Scale{scale}") : $"{reportName}-{value.Id}";

    /// <summary>
    /// Gets the label of a value: the report's label, the text or number of each key, the value's label when the report
    /// has more than one value besides its keys, and for a decimal with a scale its unit in parentheses or "scale {n}" when
    /// the unit is unknown, such as "Thermostat Setpoint Heating 1 (°C)".
    /// </summary>
    public static string GetLabel(string reportLabel, ImmutableArray<ZWaveReportValue> values, ZWaveReportValue value)
    {
        var label = reportLabel;
        var valueCount = 0;
        foreach (var candidate in values)
        {
            if (!candidate.IsKey)
            {
                valueCount++;
            }
            else if ((candidate.Text ?? candidate.Number?.ToString(CultureInfo.InvariantCulture)) is { } key)
            {
                label = $"{label} {key}";
            }
        }

        label = valueCount > 1 ? $"{label} {value.Label}" : label;
        return value switch
        {
            { Scale: null } => label,
            { Unit: { } unit } => $"{label} ({unit})",
            { Scale: { } scale } => string.Create(CultureInfo.InvariantCulture, $"{label} scale {scale}")
        };
    }
}
