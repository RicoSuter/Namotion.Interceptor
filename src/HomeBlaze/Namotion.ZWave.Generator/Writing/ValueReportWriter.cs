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
        writer.Line("public ImmutableArray<ZWaveReportValue> GetValues()");
        writer.Open();
        if (plan.HasUnitTable)
        {
            writer.Line($"var {UnitLocal} = ScaleDefinition?.Unit;");
        }

        writer.Line("return");
        writer.Line("[");
        foreach (var value in plan.Values)
        {
            writer.Line($"    new({CSharpText.Literal(value.Name)}, {GetNumber(value)}, {GetText(value)}, {GetUnit(value, plan)}, {(value.IsKey ? "true" : "false")}, {GetScale(value, plan)}),");
        }

        writer.Line("];");
        writer.Close();
    }

    /// <summary>Writes the labels of the enums whose values are texts of value reports, one overload per enum.</summary>
    public static void WriteEnumLabels(CodeWriter writer, IReadOnlyList<EnumPlan> enums)
    {
        writer.Summary("The zwave.xml labels of the enum values that value reports give as text.");
        writer.Line("internal static partial class ZWaveEnumLabels");
        writer.Open();
        var isFirst = true;
        foreach (var enumPlan in enums)
        {
            if (!isFirst)
            {
                writer.Line();
            }

            isFirst = false;
            writer.Summary($"Gets the label of a {enumPlan.Name} value, or null for a value without one.");
            writer.Line($"public static string? Get({enumPlan.Name}? value) => value switch");
            writer.Open();
            foreach (var member in enumPlan.Members)
            {
                writer.Line($"{enumPlan.Name}.{member.Name} => {CSharpText.Literal(member.Summary)},");
            }

            writer.Line("_ => null");
            writer.Close(";");
        }

        writer.Close();
    }

    private static string GetNumber(ReportValuePlan value)
    {
        var member = value.Member;
        return value.Kind switch
        {
            ReportValueKind.Flag => $"ZWaveReportValues.Number({member.Name})",
            ReportValueKind.Decimal => $"ZWaveReportValues.DecodeNumber({member.Name}, {value.Precision!.Name})",
            _ when member.IsInteger => member.Name,
            _ => $"({(member.IsNullable ? "byte?" : "byte")}){member.Name}"
        };
    }

    private static string GetText(ReportValuePlan value) => value.Enum is null ? "null" : $"ZWaveEnumLabels.Get({value.Member.Name})";

    private static string GetUnit(ReportValuePlan value, ValueReportPlan plan) => value.Kind == ReportValueKind.Decimal && plan.HasUnitTable ? UnitLocal : "null";

    // A decimal without a known unit keeps its scale, so that two scales never share a value.
    private static string GetScale(ReportValuePlan value, ValueReportPlan plan)
    {
        if (value.Kind != ReportValueKind.Decimal || value.ScaleExpression is not { } scale)
        {
            return "null";
        }

        return plan.HasUnitTable ? $"{UnitLocal} is null ? (int?){scale} : null" : $"(int?){scale}";
    }
}
