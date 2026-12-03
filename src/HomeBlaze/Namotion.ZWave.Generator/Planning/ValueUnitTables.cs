namespace Namotion.ZWave.Generator.Planning;

/// <summary>
/// The reports whose decimals have a unit table: the record's hand-written ScaleDefinition gives the unit of the scale.
/// </summary>
internal static class ValueUnitTables
{
    // Meter splits its scale into Scale bits 10, Scale bit 2 and Scale 2, which its hand-written Scale combines; the
    // three are no values of their own.
    private static readonly Dictionary<(string CommandClass, string Command), ValueUnitTable> Tables = new()
    {
        [("COMMAND_CLASS_SENSOR_MULTILEVEL", "SENSOR_MULTILEVEL_REPORT")] = new(null, []),
        [("COMMAND_CLASS_METER", "METER_REPORT")] = new("Scale", ["Scale bit 2", "Scale 2"]),
        [("COMMAND_CLASS_THERMOSTAT_SETPOINT", "THERMOSTAT_SETPOINT_REPORT")] = new(null, []),
        [("COMMAND_CLASS_HUMIDITY_CONTROL_SETPOINT", "HUMIDITY_CONTROL_SETPOINT_REPORT")] = new(null, [])
    };

    /// <summary>Gets the unit table of a report, or null when its decimals have none.</summary>
    public static ValueUnitTable? Find(string commandClass, string command) => Tables.GetValueOrDefault((commandClass, command));

    /// <exception cref="InvalidDataException">A table belongs to no report with a decimal, as a newer zwave.xml renamed it.</exception>
    public static void ThrowIfUnused(IReadOnlyList<CommandClassPlan> plans)
    {
        var used = plans
            .SelectMany(plan => plan.Commands
                .Where(command => command.ValueReport is { HasUnitTable: true })
                .Select(command => (plan.Model.XmlName, command.Model.XmlName)))
            .ToHashSet();
        var unused = Tables.Keys.Where(key => !used.Contains(key)).Select(key => $"{key.CommandClass} {key.Command}").ToArray();
        if (unused.Length > 0)
        {
            throw new InvalidDataException($"The unit tables of {string.Join(", ", unused)} belong to no report with a decimal value.");
        }
    }
}

/// <summary>A unit table of a report.</summary>
/// <param name="ScaleExpression">The C# expression of the scale when it is not the scale field next to the precision.</param>
/// <param name="ScaleFields">The zwave.xml labels of further scale fields, which are no values of their own.</param>
internal sealed record ValueUnitTable(string? ScaleExpression, IReadOnlyList<string> ScaleFields);
