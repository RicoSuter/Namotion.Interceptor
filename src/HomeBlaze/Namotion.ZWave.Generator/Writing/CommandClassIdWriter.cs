using Namotion.ZWave.Generator.Model;

namespace Namotion.ZWave.Generator.Writing;

/// <summary>
/// Writes the command class ID enum and the latest version of each command class.
/// </summary>
internal static class CommandClassIdWriter
{
    public static string Write(IReadOnlyList<CommandClassModel> commandClasses)
    {
        var writer = GeneratedFile.Begin("Namotion.ZWave.CommandClasses");
        writer.Summary("The ID of a Z-Wave command class. Any byte value is valid; the named values are the command classes this library has definitions for.");
        writer.Line("public enum ZWaveCommandClassId : byte");
        writer.Open();
        foreach (var commandClass in commandClasses)
        {
            writer.Summary(commandClass.Help);
            writer.Line($"{ZWaveNames.CommandClassName(commandClass.XmlName)} = {CSharpText.Hex(commandClass.Id)},");
        }

        writer.Close();
        writer.Line();
        writer.Summary("The command classes this library has definitions for.");
        writer.Line("public static class ZWaveCommandClasses");
        writer.Open();
        writer.Summary("Gets the latest version of a command class this library has definitions for, or 0 when it has none.");
        writer.Line("public static byte GetLatestVersion(ZWaveCommandClassId commandClass) => (byte)(commandClass switch");
        writer.Open();
        foreach (var commandClass in commandClasses)
        {
            writer.Line($"ZWaveCommandClassId.{ZWaveNames.CommandClassName(commandClass.XmlName)} => {commandClass.LatestVersion},");
        }

        writer.Line("_ => 0");
        writer.Close(");");
        writer.Close();
        return writer.ToString();
    }
}
