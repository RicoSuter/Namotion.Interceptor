using Namotion.ZWave.Generator.Planning;

namespace Namotion.ZWave.Generator.Writing;

internal static class RecordWriter
{
    public static void WriteCommand(CodeWriter writer, CommandClassPlan commandClass, CommandPlan command)
    {
        var model = command.Model;
        writer.Summary($"{model.Help} ({model.XmlName}, command class version {model.MinimumVersion} and later).");
        if (model.OpaqueReason is { } reason)
        {
            writer.Line($"/// <remarks>The payload is not decoded: {CSharpText.XmlText(reason)}</remarks>");
        }

        writer.Line($"public sealed partial record {command.TypeName} : IZWaveCommand<{command.TypeName}>");
        writer.Open();
        writer.Summary("Gets the command class of the command.");
        writer.Line($"public static ZWaveCommandClassId CommandClassId => ZWaveCommandClassId.{commandClass.Name};");
        writer.Line();
        writer.Summary("Gets the ID of the command within its command class.");
        writer.Line($"public static byte CommandId => {CSharpText.Hex(model.Id)};");
        writer.Line();
        writer.Summary("Gets the command class version that introduced the command.");
        writer.Line($"public static byte MinimumVersion => {model.MinimumVersion};");
        writer.Line();
        writer.Line("ZWaveCommandClassId IZWaveCommand.CommandClass => CommandClassId;");
        writer.Line();
        writer.Line("byte IZWaveCommand.Command => CommandId;");
        if (command.Scope is { } scope)
        {
            WriteMembers(writer, scope);
            writer.Line();
            DecodeWriter.WriteTryDecode(writer, scope);
            writer.Line();
            EncodeWriter.WriteEncodePayload(writer, scope);
        }
        else
        {
            WriteOpaqueBody(writer, command.TypeName);
        }

        writer.Close();
        foreach (var group in command.Scope?.Groups.Values ?? [])
        {
            writer.Line();
            WriteGroup(writer, group);
        }
    }

    private static void WriteGroup(CodeWriter writer, ScopePlan group)
    {
        writer.Summary(group.Summary + ".");
        writer.Line($"public sealed partial record {group.TypeName}");
        writer.Open();
        WriteMembers(writer, group);
        writer.Line();
        DecodeWriter.WriteGroupTryDecode(writer, group);
        writer.Line();
        EncodeWriter.WriteGroupEncode(writer, group);
        writer.Close();
    }

    private static void WriteMembers(CodeWriter writer, ScopePlan scope)
    {
        foreach (var member in scope.Members)
        {
            writer.Line();
            writer.Summary(member.Summary);
            writer.Line($"public {(member.IsNullable ? "" : "required ")}{member.DeclaredType} {member.Name} {{ get; init; }}");
        }
    }

    private static void WriteOpaqueBody(CodeWriter writer, string typeName)
    {
        writer.Line();
        writer.Summary("Gets the payload, not decoded.");
        writer.Line("public required ReadOnlyMemory<byte> Payload { get; init; }");
        writer.Line();
        writer.Line("/// <inheritdoc />");
        writer.Line($"public static bool TryDecode(ReadOnlySpan<byte> payload, [NotNullWhen(true)] out {typeName}? command)");
        writer.Open();
        writer.Line($"command = new {typeName} {{ Payload = payload.ToArray() }};");
        writer.Line("return true;");
        writer.Close();
        writer.Line();
        writer.Line("/// <inheritdoc />");
        writer.Line("public void EncodePayload(IBufferWriter<byte> buffer, byte version)");
        writer.Open();
        writer.Line($"ZWaveEncoding.ThrowIfVersionUnsupported(version, MinimumVersion, nameof({typeName}));");
        writer.Line("ZWaveEncoding.WriteBytes(buffer, Payload.Span);");
        writer.Close();
    }
}
