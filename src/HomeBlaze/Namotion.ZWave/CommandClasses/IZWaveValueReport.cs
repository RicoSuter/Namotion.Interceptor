using System.Collections.Immutable;

namespace Namotion.ZWave.CommandClasses;

/// <summary>
/// A report whose fields carry readings, which <see cref="GetValues"/> gives as labeled values without knowledge of its
/// command class. The records of the command classes without readings, such as Association or Version, the supported,
/// capability, logging and configuration reports, and the Protection EC and Protection Timeout reports do not implement it.
/// </summary>
public interface IZWaveValueReport : IZWaveCommand
{
    /// <summary>Gets the stable name of the report, the record name without "Report", such as "ThermostatSetpoint".</summary>
    string Id { get; }

    /// <summary>Gets the label of the report in zwave.xml without the trailing "Report", such as "Thermostat Setpoint".</summary>
    string Label { get; }

    /// <summary>
    /// Gets the values of the report. Returns no values for a report whose key is a placeholder value, such as thermostat
    /// setpoint type 0 (not supported) or the reserved humidity setpoint type 0; otherwise the values of the report type in
    /// a stable order, the same ids and labels for every report of the type, where a field the report lacks has neither a
    /// number nor a text. Byte blocks other than decimal values and repeated groups are left out. Never throws.
    /// </summary>
    ImmutableArray<ZWaveReportValue> GetValues();
}
