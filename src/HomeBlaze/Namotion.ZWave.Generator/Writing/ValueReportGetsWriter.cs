using Namotion.ZWave.Generator.Planning;

namespace Namotion.ZWave.Generator.Writing;

/// <summary>
/// Writes the table of the parameterless Gets whose reports implement IZWaveValueReport, per command class.
/// </summary>
internal static class ValueReportGetsWriter
{
    public static string Write(IReadOnlyList<CommandClassPlan> plans)
    {
        var withGets = plans
            .Select(plan => (plan.Name, Reports: plan.Commands.Where(command => command.ValueReport?.ParameterlessGet is not null).ToList()))
            .Where(entry => entry.Reports.Count > 0)
            .ToList();

        var writer = GeneratedFile.Begin("Namotion.ZWave.Network", "System.Collections.Immutable", "Namotion.ZWave.CommandClasses");
        writer.Summary("The parameterless Gets of each command class whose reports implement IZWaveValueReport, which the refresh sends.");
        writer.Line("internal static class ValueReportGets");
        writer.Open();
        foreach (var (name, reports) in withGets)
        {
            writer.Line($"private static readonly ImmutableArray<ValueReportGet> {name} =");
            writer.Line("[");
            foreach (var report in reports)
            {
                var get = report.ValueReport!.ParameterlessGet!.TypeName;
                writer.Line($"    new({get}.MinimumVersion, static (endpoint, cancellationToken) => endpoint.GetOrNullAsync<{report.TypeName}>(new {get}(), null, cancellationToken)),");
            }

            writer.Line("];");
            writer.Line();
        }

        writer.Summary("Gets the Gets of a command class in the order of their reports, or none.");
        writer.Line("public static ImmutableArray<ValueReportGet> Get(ZWaveCommandClassId commandClass) => commandClass switch");
        writer.Open();
        foreach (var (name, _) in withGets)
        {
            writer.Line($"ZWaveCommandClassId.{name} => {name},");
        }

        writer.Line("_ => ImmutableArray<ValueReportGet>.Empty");
        writer.Close(";");
        writer.Close();
        return writer.ToString();
    }
}
