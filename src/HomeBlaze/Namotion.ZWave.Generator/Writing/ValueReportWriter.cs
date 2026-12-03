using Namotion.ZWave.Generator.Planning;

namespace Namotion.ZWave.Generator.Writing;

/// <summary>
/// Writes the IZWaveValueReport members of a report record and the enum labels its values use.
/// </summary>
internal static class ValueReportWriter
{
    private const string UnitLocal = "unit";

    public static void WriteMembers(CodeWriter writer, ValueReportPlan plan)
    {
        writer.Line();
        writer.Line("/// <inheritdoc />");
        writer.Line($"string IZWaveValueReport.Label => {CSharpText.Literal(plan.Label)};");
        writer.Line();
        writer.Line("/// <inheritdoc />");
        if (plan.HasUnitTable)
        {
            writer.Line("public ImmutableArray<ZWaveReportValue> GetValues()");
            writer.Open();
            writer.Line($"var {UnitLocal} = ScaleDefinition?.Unit;");
            writer.Line("return");
            WriteValues(writer, plan);
            writer.Close();
        }
        else
        {
            writer.Line("public ImmutableArray<ZWaveReportValue> GetValues() =>");
            WriteValues(writer, plan);
        }
    }

    /// <summary>Writes the labels of the enums whose values are texts of value reports, one overload per enum.</summary>
    public static void WriteEnumLabels(CodeWriter writer, IReadOnlyList<EnumLabelsPlan> enums)
    {
        writer.Summary("The zwave.xml labels of the enum values that value reports give as text.");
        writer.Line("internal static partial class ZWaveEnumLabels");
        writer.Open();
        for (var index = 0; index < enums.Count; index++)
        {
            var labels = enums[index];
            if (index > 0)
            {
                writer.Line();
            }

            writer.Summary($"Gets the label of a {labels.EnumName} value, or null for a value without one.");
            writer.Line($"public static string? Get({labels.EnumName}? value) => value switch");
            writer.Open();
            foreach (var member in labels.Members)
            {
                writer.Line($"{labels.EnumName}.{member.Name} => {CSharpText.Literal(member.Summary)},");
            }

            writer.Line("_ => null");
            writer.Close(";");
        }

        writer.Close();
    }

    private static void WriteValues(CodeWriter writer, ValueReportPlan plan)
    {
        writer.Line("[");
        foreach (var value in plan.Values)
        {
            writer.Line($"    new({CSharpText.Literal(value.Name)}, {GetNumber(value)}, {GetText(value)}, {GetUnit(value, plan)}, {(value.IsKey ? "true" : "false")}, {GetScale(value)}),");
        }

        writer.Line("];");
    }

    private static string GetNumber(ReportValuePlan value)
    {
        var member = value.Member;
        return value.Kind switch
        {
            ReportValueKind.Flag => $"ZWaveReportValues.Number({member.Name})",
            ReportValueKind.Decimal when value.Size is { } size => $"ZWaveReportValues.DecodeNumber({member.Name}, {value.Precision!.Name}, {size.Name})",
            ReportValueKind.Decimal => $"ZWaveReportValues.DecodeNumber({member.Name}, {value.Precision!.Name})",
            _ when member.IsInteger => member.Name,
            _ => $"({(member.IsNullable ? "byte?" : "byte")}){member.Name}"
        };
    }

    private static string GetText(ReportValuePlan value) => value.Labels is null ? "null" : $"ZWaveEnumLabels.Get({value.Member.Name})";

    private static string GetUnit(ReportValuePlan value, ValueReportPlan plan) => value.Kind == ReportValueKind.Decimal && plan.HasUnitTable ? UnitLocal : "null";

    private static string GetScale(ReportValuePlan value)
        => value.ScaleExpression is { } scale ? $"(int?){scale}" : "null";
}
