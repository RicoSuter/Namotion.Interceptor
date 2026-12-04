using Namotion.ZWave.Generator.Planning;

namespace Namotion.ZWave.Generator.Writing;

/// <summary>
/// Writes one file per command class: its enums, its command records and their group entry records.
/// </summary>
internal static class CommandClassFileWriter
{
    public static string Write(CommandClassPlan commandClass)
    {
        var writer = GeneratedFile.Begin("Namotion.ZWave.CommandClasses", "System.Buffers", "System.Collections.Immutable", "System.Diagnostics.CodeAnalysis");
        var isFirst = true;
        foreach (var enumPlan in commandClass.Enums)
        {
            Separate(writer, ref isFirst);
            writer.Summary(enumPlan.Summary);
            writer.Line($"public enum {enumPlan.Name} : byte");
            writer.Open();
            foreach (var member in enumPlan.Members)
            {
                writer.Summary(member.Summary);
                writer.Line($"{member.Name} = {CSharpText.Hex(member.Value)},");
            }

            writer.Close();
        }

        foreach (var command in commandClass.Commands)
        {
            Separate(writer, ref isFirst);
            RecordWriter.WriteCommand(writer, commandClass, command);
        }

        var labeledEnums = commandClass.Commands
            .SelectMany(command => command.ValueReport?.Values ?? [])
            .Select(value => value.Labels)
            .OfType<EnumLabelsPlan>()
            .Distinct()
            .OrderBy(labels => labels.EnumName, StringComparer.Ordinal)
            .ToList();
        if (labeledEnums.Count > 0)
        {
            Separate(writer, ref isFirst);
            ValueReportWriter.WriteEnumLabels(writer, labeledEnums);
        }

        return writer.ToString();
    }

    private static void Separate(CodeWriter writer, ref bool isFirst)
    {
        if (!isFirst)
        {
            writer.Line();
        }

        isFirst = false;
    }
}
