using Namotion.ZWave.Generator.Planning;

namespace Namotion.ZWave.Generator.Writing;

internal static class DecoderWriter
{
    public static string Write(IReadOnlyList<CommandClassPlan> plans)
    {
        var writer = GeneratedFile.Begin("Namotion.ZWave.CommandClasses");
        writer.Summary("Decodes commands into the generated records.");
        writer.Line("public static class ZWaveCommandDecoder");
        writer.Open();
        writer.Summary("Decodes a command: the command class ID, the command ID and the payload. Never throws: a command without a definition, or one its definition rejects, becomes an UnknownCommand.");
        writer.Line("public static IZWaveCommand Decode(ReadOnlySpan<byte> command)");
        writer.Open();
        writer.Line("if (command.Length < 2)");
        writer.Open();
        writer.Line("return UnknownCommand.Create(command, UnknownCommandReason.Malformed);");
        writer.Close();
        writer.Line();
        writer.Line("return Decode(command[0], command[1], command[2..]);");
        writer.Close();
        writer.Line();
        writer.Summary("Decodes a command from its command class ID, command ID and payload. Never throws: a command without a definition, or one its definition rejects, becomes an UnknownCommand.");
        writer.Line("public static IZWaveCommand Decode(byte commandClass, byte command, ReadOnlySpan<byte> payload)");
        writer.Open();
        writer.Line("return (commandClass, command) switch");
        writer.Open();
        foreach (var plan in plans)
        {
            foreach (var command in plan.Commands)
            {
                var mask = command.Model.CommandMask;
                writer.Line(mask == byte.MaxValue
                    ? $"({CSharpText.Hex(plan.Model.Id)}, {CSharpText.Hex(command.Model.Id)}) => Decode<{command.TypeName}>(commandClass, command, payload),"
                    : $"({CSharpText.Hex(plan.Model.Id)}, var id) when (id & {CSharpText.Hex(mask)}) == {CSharpText.Hex(command.Model.Id)} => new {command.TypeName} {{ CommandData = (byte)(id & {CSharpText.Hex((byte)~mask)}), Payload = payload.ToArray() }},");
            }
        }

        writer.Line("_ => Unknown(commandClass, command, payload, UnknownCommandReason.Unknown)");
        writer.Close(";");
        writer.Close();
        writer.Line();
        writer.Line("private static IZWaveCommand Decode<T>(byte commandClass, byte command, ReadOnlySpan<byte> payload)");
        writer.Line("    where T : class, IZWaveCommand<T>");
        writer.Line("    => T.TryDecode(payload, out var decoded) ? decoded : Unknown(commandClass, command, payload, UnknownCommandReason.Malformed);");
        writer.Line();
        writer.Line("private static UnknownCommand Unknown(byte commandClass, byte command, ReadOnlySpan<byte> payload, UnknownCommandReason reason)");
        writer.Line("    => new((ZWaveCommandClassId)commandClass, command, payload.ToArray(), reason);");
        writer.Close();
        return writer.ToString();
    }
}
