using System.Globalization;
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
        writer.Line($"string IZWaveValueReport.Id => {CSharpText.Literal(plan.Id)};");
        writer.Line();
        writer.Line("/// <inheritdoc />");
        writer.Line($"string IZWaveValueReport.Label => {CSharpText.Literal(plan.Label)};");
        writer.Line();
        writer.Line("/// <inheritdoc />");
        var placeholderKeys = plan.Values.Where(value => value.IsKey && value.Labels is { HasEmptyReportPlaceholders: true }).ToList();
        if (!plan.HasUnitTable && placeholderKeys.Count == 0)
        {
            writer.Line("public ImmutableArray<ZWaveReportValue> GetValues() =>");
            WriteValues(writer, plan);
            return;
        }

        writer.Line("public ImmutableArray<ZWaveReportValue> GetValues()");
        writer.Open();
        foreach (var key in placeholderKeys)
        {
            writer.Line($"if ({key.Member.Name} is {string.Join(" or ", GetPlaceholderPatterns(key.Labels!))})");
            writer.Open();
            writer.Line("return [];");
            writer.Close();
            writer.Line();
        }

        if (plan.HasUnitTable)
        {
            writer.Line($"var {UnitLocal} = ScaleDefinition?.Unit;");
        }

        writer.Line("return");
        WriteValues(writer, plan);
        writer.Close();
    }

    /// <summary>Writes the labels and member names of the enums whose values are texts of value reports, one overload per enum.</summary>
    public static void WriteEnumLabels(CodeWriter writer, IReadOnlyList<EnumLabelsPlan> enums)
    {
        writer.Summary("The zwave.xml labels and the member names of the enum values that value reports give as text.");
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
            writer.Line();
            writer.Summary($"Gets the member name of a {labels.EnumName} value that has a label, or null.");
            writer.Line($"public static string? GetId({labels.EnumName}? value) => value switch");
            writer.Open();
            foreach (var member in labels.Members)
            {
                writer.Line($"{labels.EnumName}.{member.Name} => {CSharpText.Literal(member.Name)},");
            }

            writer.Line("_ => null");
            writer.Close(";");
        }

        writer.Close();
    }

    // A reserved gap is no member, so it is matched by its number.
    private static IEnumerable<string> GetPlaceholderPatterns(EnumLabelsPlan labels)
        => labels.EmptyReportPlaceholders.Select(member => $"{labels.EnumName}.{member.Name}")
            .Concat(labels.EmptyReportPlaceholderGaps.Select(value => $"({labels.EnumName}){value.ToString(CultureInfo.InvariantCulture)}"));

    private static void WriteValues(CodeWriter writer, ValueReportPlan plan)
    {
        writer.Line("[");
        foreach (var value in plan.Values)
        {
            writer.Line($"    new() {{ {string.Join(", ", GetInitializers(value, plan))} }},");
        }

        writer.Line("];");
    }

    // Members that keep their default value are left out.
    private static IEnumerable<string> GetInitializers(ReportValuePlan value, ValueReportPlan plan)
    {
        yield return $"Id = {CSharpText.Literal(value.Member.Name)}";
        yield return $"Label = {CSharpText.Literal(value.Label)}";
        yield return $"Number = {GetNumber(value)}";
        if (value.Labels is not null)
        {
            yield return $"Text = ZWaveEnumLabels.Get({value.Member.Name})";
            yield return $"TextId = ZWaveEnumLabels.GetId({value.Member.Name})";
        }

        if (value.Kind == ReportValueKind.Decimal && plan.HasUnitTable)
        {
            yield return $"Unit = {UnitLocal}";
        }

        if (value.IsKey)
        {
            yield return "IsKey = true";
        }

        if (value.ScaleExpression is { } scale)
        {
            yield return $"Scale = (int?){scale}";
        }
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
}
