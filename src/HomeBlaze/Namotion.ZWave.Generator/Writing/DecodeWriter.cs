using Namotion.ZWave.Generator.Model;
using Namotion.ZWave.Generator.Planning;
using static Namotion.ZWave.Generator.Writing.Expressions;

namespace Namotion.ZWave.Generator.Writing;

internal static class DecodeWriter
{
    public static void WriteTryDecode(CodeWriter writer, ScopePlan scope)
    {
        writer.Line("/// <inheritdoc />");
        writer.Line($"public static bool TryDecode(ReadOnlySpan<byte> payload, [NotNullWhen(true)] out {scope.TypeName}? command)");
        writer.Open();
        if (scope.Parameters.Count == 0)
        {
            writer.Line($"command = new {scope.TypeName}();");
            writer.Line("return true;");
        }
        else
        {
            writer.Line("command = null;");
            writer.Line("var reader = new ZWaveReader(payload);");
            WriteBody(writer, scope, "command");
        }

        writer.Close();
    }

    public static void WriteGroupTryDecode(CodeWriter writer, ScopePlan scope)
    {
        writer.Line($"internal static bool TryDecodeList(ref ZWaveReader reader, int count, out ImmutableArray<{scope.TypeName}> entries)");
        writer.Open();
        writer.Line($"var builder = ImmutableArray.CreateBuilder<{scope.TypeName}>(Math.Min(Math.Max(count, 0), reader.Remaining));");
        writer.Line("while (count < 0 ? !reader.IsEnd : builder.Count < count)");
        writer.Open();
        writer.Line("if (!TryDecode(ref reader, out var entry))");
        writer.Open();
        writer.Line("entries = default;");
        writer.Line("return false;");
        writer.Close();
        writer.Line();
        writer.Line("builder.Add(entry);");
        writer.Close();
        writer.Line();
        writer.Line("entries = builder.DrainToImmutable();");
        writer.Line("return true;");
        writer.Close();
        writer.Line();
        writer.Line($"private static bool TryDecode(ref ZWaveReader reader, [NotNullWhen(true)] out {scope.TypeName}? entry)");
        writer.Open();
        writer.Line("entry = null;");
        WriteBody(writer, scope, "entry");
        writer.Close();
    }

    private static void WriteBody(CodeWriter writer, ScopePlan scope, string result)
    {
        if (scope.Parameters.Any(scope.IsOptional))
        {
            writer.Line("var truncated = false;");
        }

        foreach (var parameter in scope.Parameters)
        {
            WriteRead(writer, scope, parameter);
        }

        writer.Line($"{result} = new {scope.TypeName}");
        writer.Open();
        foreach (var member in scope.Members)
        {
            writer.Line($"{member.Name} = {GetValue(member)},");
        }

        writer.Close(";");
        writer.Line("return true;");
    }

    private static void WriteRead(CodeWriter writer, ScopePlan scope, ParameterModel parameter)
    {
        var local = Local(parameter.Key);
        var isNeeded = IsNeeded(scope, parameter);
        if (!scope.IsOptional(parameter))
        {
            writer.Line($"if (!{ReadCall(scope, parameter, isNeeded ? $"out var {local}" : "out _")}) return false;");
            return;
        }

        var condition = parameter.Condition is { } presence ? " && " + Expressions.Condition(scope, presence, LocalValue(scope, presence.ParameterKey)) : "";
        if (!isNeeded)
        {
            writer.Line($"if (!truncated{condition} && !{ReadCall(scope, parameter, "out _")}) truncated = true;");
            return;
        }

        var read = ReadCall(scope, parameter, $"out var {local}Value");
        var assign = $"{{ {local} = {(parameter is BytesParameter ? $"{local}Value.ToArray()" : $"{local}Value")}; }} else {{ truncated = true; }}";
        writer.Line($"{GetLocalType(scope, parameter)}? {local} = null;");
        if (parameter.Condition is null)
        {
            writer.Line($"if (!truncated && {read}) {assign}");
            return;
        }

        // An unmet condition leaves the parameter absent without truncating the parameters after it.
        writer.Line($"if (!truncated{condition})");
        writer.Open();
        writer.Line($"if ({read}) {assign}");
        writer.Close();
    }

    private static bool IsNeeded(ScopePlan scope, ParameterModel parameter) => parameter switch
    {
        BytesParameter or GroupParameter => true,
        _ => GetValueMembers(scope, parameter).Count > 0 || scope.IsConditionTarget(parameter.Key)
    };

    private static string ReadCall(ScopePlan scope, ParameterModel parameter, string target) => parameter switch
    {
        IntegerParameter integer => $"reader.{ReadMethod(integer.Width)}({target})",
        StructByteParameter => $"reader.TryReadByte({target})",
        BytesParameter bytes => $"reader.TryReadBytes({Size(scope, bytes.Size)}, {target})",
        GroupParameter group => $"{scope.Groups[group.Key].TypeName}.TryDecodeList(ref reader, {GroupCount(scope, group)}, {target})",
        _ => throw new InvalidOperationException($"Unknown parameter {parameter.XmlName}.")
    };

    // TryDecodeList reads until the end for a negative count, so a count read from the payload must never be negative,
    // and an entry must consume at least one byte, or reading until the end would never finish.
    private static string GroupCount(ScopePlan scope, GroupParameter group)
    {
        switch (group.Count)
        {
            case RestSize { Change: 0 }:
                if (group.Parameters.Sum(parameter => LayoutValidator.GetFixedWidth(parameter) ?? 0) == 0)
                {
                    throw new InvalidDataException($"An entry of '{group.XmlName}' in {scope.TypeName} may be empty, so it cannot repeat until the end of the payload.");
                }

                return "-1";
            case ReferencedSize { Change: 0 } count:
                return Size(scope, count);
            default:
                throw new InvalidDataException($"The count of '{group.XmlName}' in {scope.TypeName} has a size change, which groups do not support.");
        }
    }

    private static string Size(ScopePlan scope, SizeSource size) => size switch
    {
        FixedSize fixedSize => CSharpText.Integer(fixedSize.Length),
        RestSize rest => "reader.Remaining" + Change(rest.Change),
        ReferencedSize referenced => Masked(LocalValue(scope, referenced.ParameterKey), referenced.Mask, referenced.Shift) + Change(referenced.Change),
        _ => throw new InvalidOperationException("Unknown size.")
    };

    /// <summary>The value of a decoded parameter's local: unwrapped when the parameter is optional.</summary>
    private static string LocalValue(ScopePlan scope, int parameterKey)
        => scope.IsOptional(scope.GetParameter(parameterKey)) ? Local(parameterKey) + ".GetValueOrDefault()" : Local(parameterKey);

    /// <summary>(value &amp; mask) &gt;&gt; shift, for a byte value.</summary>
    private static string Masked(string value, byte mask, int shift) => (mask, shift) switch
    {
        (0xFF, 0) => value,
        (_, 0) => $"({value} & {CSharpText.Hex(mask)})",
        _ => $"(({value} & {CSharpText.Hex(mask)}) >> {CSharpText.Integer(shift)})"
    };

    private static string ReadMethod(int width) => width switch
    {
        1 => "TryReadByte",
        2 => "TryReadUInt16",
        3 => "TryReadUInt24",
        _ => "TryReadUInt32"
    };

    private static string GetLocalType(ScopePlan scope, ParameterModel parameter) => parameter switch
    {
        IntegerParameter integer => CommandPlanner.GetIntegerType(integer.Width),
        StructByteParameter => "byte",
        BytesParameter => "ReadOnlyMemory<byte>",
        GroupParameter group => $"ImmutableArray<{scope.Groups[group.Key].TypeName}>",
        _ => throw new InvalidOperationException($"Unknown parameter {parameter.XmlName}.")
    };

    private static string GetValue(MemberPlan member)
    {
        var local = Local(member.Key.ParameterKey);
        if (member.Field is { } field)
        {
            return member.IsNullable
                ? $"{local}.HasValue ? ({member.TypeName}?)({GetFieldValue(member, field, local + ".GetValueOrDefault()")}) : null"
                : GetFieldValue(member, field, local);
        }

        return member.Parameter switch
        {
            IntegerParameter when member.IsInteger => local,
            IntegerParameter => $"({member.DeclaredType}){local}",
            BytesParameter when !member.IsNullable => local + ".ToArray()",
            _ => local
        };
    }

    private static string GetFieldValue(MemberPlan member, FieldModel field, string value) => field.Kind switch
    {
        FieldKind.Flag => $"({value} & {CSharpText.Hex(field.Mask)}) != 0",
        _ => $"({member.TypeName}){Masked(value, field.Mask, field.Shift)}"
    };
}
