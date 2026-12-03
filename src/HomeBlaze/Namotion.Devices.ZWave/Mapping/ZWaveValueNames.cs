using System.Collections.Immutable;
using System.Globalization;
using Namotion.ZWave.CommandClasses;

namespace Namotion.Devices.ZWave.Mapping;

/// <summary>Names the <see cref="ZWaveValue"/> entries of report values without a typed mapping.</summary>
internal static class ZWaveValueNames
{
    /// <summary>Gets the name of a report: its label, then the text or number of each key, such as "Thermostat Setpoint Heating 1".</summary>
    public static string GetReportName(string label, ImmutableArray<ZWaveReportValue> values)
    {
        var name = label;
        foreach (var value in values)
        {
            if (value.IsKey && (value.Text ?? value.Number?.ToString(CultureInfo.InvariantCulture)) is { } key)
            {
                name = $"{name} {key}";
            }
        }

        return name;
    }

    /// <summary>
    /// Gets the name of a value: the report name, then the value's label when the report has more than one value besides
    /// its keys, then "scale {n}" for a scale without a known unit.
    /// </summary>
    public static string GetValueName(string reportName, ZWaveReportValue value, int valueCount)
    {
        var name = valueCount > 1 ? $"{reportName} {value.Name}" : reportName;
        return value.Unit is null && value.Scale is { } scale ? $"{name} scale {scale.ToString(CultureInfo.InvariantCulture)}" : name;
    }

    /// <summary>Counts the values of a report besides its keys.</summary>
    public static int CountValues(ImmutableArray<ZWaveReportValue> values)
    {
        var count = 0;
        foreach (var value in values)
        {
            if (!value.IsKey)
            {
                count++;
            }
        }

        return count;
    }
}
