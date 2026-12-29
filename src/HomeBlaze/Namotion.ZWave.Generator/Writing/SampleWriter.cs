using Namotion.ZWave.Generator.Planning;

namespace Namotion.ZWave.Generator.Writing;

internal static class SampleWriter
{
    public static string Write(IReadOnlyList<CommandClassPlan> plans)
    {
        var writer = GeneratedFile.Begin("Namotion.ZWave.Tests.CommandClasses.Generated", "Namotion.ZWave.Tests.CommandClasses");
        writer.Line("internal static class ZWaveCommandSamples");
        writer.Open();
        writer.Line("public static IReadOnlyList<ZWaveCommandSample> All { get; } =");
        writer.Line("[");
        foreach (var plan in plans)
        {
            foreach (var command in plan.Commands)
            {
                var payload = string.Join(", ", SampleBuilder.Build(command).Select(CSharpText.Hex));
                var mask = command.Model.CommandMask == byte.MaxValue ? "" : $", CommandMask: {CSharpText.Hex(command.Model.CommandMask)}";
                writer.Line($"    new(\"{command.TypeName}\", {CSharpText.Hex(plan.Model.Id)}, {CSharpText.Hex(command.Model.Id)}, {command.Model.MinimumVersion}, {plan.Model.LatestVersion}, [{payload}]{mask}),");
            }
        }

        writer.Line("];");
        writer.Close();
        return writer.ToString();
    }
}
