using Namotion.ZWave.Generator.Model;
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

        writer.Line($"public sealed partial record {command.TypeName} : IZWaveCommand<{command.TypeName}>{(command.ValueReport is null ? "" : ", IZWaveValueReport")}");
        writer.Open();
        writer.Line("/// <inheritdoc />");
        writer.Line($"public static ZWaveCommandClassId CommandClassId => ZWaveCommandClassId.{commandClass.Name};");
        writer.Line();
        writer.Line("/// <inheritdoc />");
        writer.Line($"public static byte CommandId => {CSharpText.Hex(model.Id)};");
        writer.Line();
        writer.Line("/// <inheritdoc />");
        writer.Line($"public static byte MinimumVersion => {model.MinimumVersion};");
        writer.Line();
        writer.Line("ZWaveCommandClassId IZWaveCommand.CommandClass => CommandClassId;");
        writer.Line();
        var dataMask = (byte)~model.CommandMask;
        writer.Line(dataMask == 0 ? "byte IZWaveCommand.Command => CommandId;" : $"byte IZWaveCommand.Command => (byte)(CommandId | (CommandData & {CSharpText.Hex(dataMask)}));");
        if (command.Scope is { } scope)
        {
            WriteMembers(writer, scope);
            writer.Line();
            DecodeWriter.WriteTryDecode(writer, scope);
            writer.Line();
            EncodeWriter.WriteEncodePayload(writer, scope);
            if (command.ValueReport is { } valueReport)
            {
                ValueReportWriter.WriteMembers(writer, valueReport);
            }

            WriteEquality(writer, command.TypeName, GetEqualities(scope));
        }
        else
        {
            WriteOpaqueBody(writer, command.TypeName, dataMask);
            WriteEquality(writer, command.TypeName, dataMask == 0 ? [("Payload", MemberEquality.Bytes)] : [("CommandData", MemberEquality.Scalar), ("Payload", MemberEquality.Bytes)]);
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
        WriteEquality(writer, group.TypeName, GetEqualities(group));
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

    private enum MemberEquality
    {
        Scalar,
        Bytes,
        Array
    }

    // The synthesized equality compares ReadOnlyMemory<byte> and ImmutableArray<T> by reference, so a record with such a
    // member compares by content instead; any other record keeps the synthesized equality.
    private static void WriteEquality(CodeWriter writer, string typeName, IReadOnlyList<(string Name, MemberEquality Equality)> members)
    {
        if (members.All(member => member.Equality == MemberEquality.Scalar))
        {
            return;
        }

        writer.Line();
        writer.Line("/// <summary>");
        writer.Line("/// Gets whether the other record has the same values; bytes and entries compare by content.");
        writer.Line("/// </summary>");
        writer.Line($"public bool Equals({typeName}? other)");
        writer.Line("    => other is not null");
        for (var index = 0; index < members.Count; index++)
        {
            var (name, equality) = members[index];
            var comparison = equality switch
            {
                MemberEquality.Bytes => $"ZWaveEquality.BytesEqual({name}, other.{name})",
                MemberEquality.Array => $"ZWaveEquality.ArraysEqual({name}, other.{name})",
                _ => $"{name} == other.{name}"
            };
            writer.Line($"       && {comparison}{(index == members.Count - 1 ? ";" : "")}");
        }

        writer.Line();
        writer.Line("/// <inheritdoc />");
        writer.Line("public override int GetHashCode()");
        writer.Open();
        writer.Line("var hash = new HashCode();");
        foreach (var (name, equality) in members)
        {
            writer.Line(equality switch
            {
                MemberEquality.Bytes => $"ZWaveEquality.AddBytes(ref hash, {name});",
                MemberEquality.Array => $"ZWaveEquality.AddArray(ref hash, {name});",
                _ => $"hash.Add({name});"
            });
        }

        writer.Line("return hash.ToHashCode();");
        writer.Close();
    }

    private static List<(string Name, MemberEquality Equality)> GetEqualities(ScopePlan scope)
        => scope.Members.Select(member => (member.Name, member.Parameter switch
        {
            BytesParameter => MemberEquality.Bytes,
            GroupParameter => MemberEquality.Array,
            _ => MemberEquality.Scalar
        })).ToList();

    private static void WriteOpaqueBody(CodeWriter writer, string typeName, byte dataMask)
    {
        if (dataMask != 0)
        {
            writer.Line();
            writer.Summary($"Gets the data in the bits {CSharpText.Hex(dataMask)} of the command byte, which TryDecode does not see; ZWaveCommandDecoder sets it.");
            writer.Line("public byte CommandData { get; init; }");
        }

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
        if (dataMask != 0)
        {
            writer.Line($"_ = ZWaveEncoding.Field(CommandData, {CSharpText.Hex(dataMask)}, 0, nameof(CommandData));");
        }

        writer.Line("ZWaveEncoding.WriteBytes(buffer, Payload.Span);");
        writer.Close();
    }
}
