using Namotion.ZWave.Generator.Model;
using Namotion.ZWave.Generator.Planning;
using static Namotion.ZWave.Generator.Writing.Expressions;

namespace Namotion.ZWave.Generator.Writing;

internal static class EncodeWriter
{
    public static void WriteEncodePayload(CodeWriter writer, ScopePlan scope)
    {
        writer.Line("/// <inheritdoc />");
        writer.Line("public void EncodePayload(IBufferWriter<byte> buffer, byte version)");
        writer.Open();
        writer.Line($"ZWaveEncoding.ThrowIfVersionUnsupported(version, MinimumVersion, nameof({scope.TypeName}));");
        WriteBody(writer, scope, writeVersionChecks: true);
        writer.Close();
    }

    public static void WriteGroupEncode(CodeWriter writer, ScopePlan scope)
    {
        writer.Line("internal void Encode(IBufferWriter<byte> buffer)");
        writer.Open();
        WriteBody(writer, scope, writeVersionChecks: false);
        writer.Close();
    }

    private static void WriteBody(CodeWriter writer, ScopePlan scope, bool writeVersionChecks)
    {
        var versionThreshold = scope.BaseVersion;
        var knownPresent = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < scope.Parameters.Count; index++)
        {
            var parameter = scope.Parameters[index];
            if (writeVersionChecks && parameter.MinimumVersion > versionThreshold)
            {
                writer.Line($"if (version < {parameter.MinimumVersion}) return;");
                versionThreshold = parameter.MinimumVersion;
            }

            if (parameter.Condition is { } condition)
            {
                WriteConditional(writer, scope, index, condition);
                continue;
            }

            if (scope.IsOptional(parameter) && !WriteStopIfMissing(writer, scope, index, knownPresent))
            {
                return;
            }

            WriteValue(writer, scope, parameter);
        }
    }

    private static void WriteConditional(CodeWriter writer, ScopePlan scope, int index, PresenceCondition condition)
    {
        var parameter = scope.Parameters[index];
        var members = GetOwnMembers(scope, parameter);
        if (members.Count == 0)
        {
            throw new InvalidDataException($"The conditional parameter '{parameter.XmlName}' of {scope.TypeName} has no member that says whether it is present.");
        }

        // A decoded record of a truncated frame lacks the conditional parameter and everything after it; it encodes back to the same bytes.
        writer.Line($"if ({Expressions.Condition(scope, condition, Local(condition.ParameterKey))})");
        writer.Open();
        var present = GetPresence(scope, parameter, members);
        WriteStop(writer, scope, index, present);
        WriteMissingFields(writer, scope, parameter, present);
        WriteValue(writer, scope, parameter);
        writer.Close();
        writer.Line($"else if ({AnySet(members)}) throw ZWaveEncoding.UnexpectedParameter(nameof({scope.TypeName}), {NameLiteral(scope, parameter)});");
    }

    // Returns false when the parameter can never be present, so nothing after it is written.
    private static bool WriteStopIfMissing(CodeWriter writer, ScopePlan scope, int index, HashSet<string> knownPresent)
    {
        var parameter = scope.Parameters[index];
        var own = GetOwnMembers(scope, parameter);

        // A parameter without members of its own (reserved, or a size field) is written when a later parameter is; a size field without its sized parameters stores 0.
        var present = scope.GetMembers(parameter.Key).Any() ? GetPresence(scope, parameter, own) : own.Concat(GetLaterMembers(scope, index)).Distinct().ToList();
        if (present.Count == 0)
        {
            writer.Line("return;");
            return false;
        }

        if (present.Any(member => knownPresent.Contains(member.Name)))
        {
            return true;
        }

        WriteStop(writer, scope, index, present);
        WriteMissingFields(writer, scope, parameter, present);
        if (present.Count == 1)
        {
            knownPresent.Add(present[0].Name);
        }

        return true;
    }

    // The fields of a STRUCT_BYTE and the parameters it sizes decide whether it is present, so a version that lacks
    // its fields still writes the size of a parameter with a value.
    private static List<MemberPlan> GetPresence(ScopePlan scope, ParameterModel parameter, List<MemberPlan> own)
    {
        if (parameter is not StructByteParameter structByte || scope.GetMembers(parameter.Key).ToList() is not { Count: > 0 } fields)
        {
            return own;
        }

        var sized = structByte.Fields
            .SelectMany(field => scope.GetSizedBy(structByte.Key, field.Mask))
            .SelectMany(sizedParameter => scope.GetMembers(sizedParameter.Key));
        return fields.Concat(sized).Distinct().ToList();
    }

    // A STRUCT_BYTE is one byte, so its fields are set together or not at all, as decoding returns them, also with a
    // parameter it sizes; a field that the version lacks may be missing.
    private static void WriteMissingFields(CodeWriter writer, ScopePlan scope, ParameterModel parameter, List<MemberPlan> present)
    {
        if (parameter is not StructByteParameter structByte || present.Count < 2)
        {
            return;
        }

        var fields = scope.GetMembers(parameter.Key).ToList();

        var lowestVersion = Math.Max(scope.BaseVersion, structByte.MinimumVersion);
        foreach (var field in fields)
        {
            var versionCheck = field.Field!.MinimumVersion > lowestVersion ? $"version >= {field.Field.MinimumVersion} && " : "";
            writer.Line($"if ({versionCheck}{field.Name} is null) throw ZWaveEncoding.MissingParameter(nameof({scope.TypeName}), nameof({field.Name}));");
        }
    }

    // Stops when the parameter is absent, and fails when a later parameter is set. Every member here is nullable, as a
    // required parameter never follows an optional one.
    private static void WriteStop(CodeWriter writer, ScopePlan scope, int index, List<MemberPlan> present)
    {
        var laterOnly = GetLaterMembers(scope, index).Except(present).ToList();
        if (laterOnly.Count == 0)
        {
            writer.Line($"if ({AllNull(present)}) return;");
            return;
        }

        writer.Line($"if ({AllNull(present)})");
        writer.Open();
        writer.Line($"if ({AnySet(laterOnly)}) throw ZWaveEncoding.MissingParameter(nameof({scope.TypeName}), {NameLiteral(scope, scope.Parameters[index])});");
        writer.Line("return;");
        writer.Close();
    }

    private static string NameLiteral(ScopePlan scope, ParameterModel parameter)
        => CSharpText.Literal(GetOwnMembers(scope, parameter).FirstOrDefault()?.Name ?? parameter.XmlName);

    private static string NameArgument(ScopePlan scope, ParameterModel parameter)
        => scope.FindMember(parameter.Key) is { } member ? $"nameof({member.Name})" : CSharpText.Literal(parameter.XmlName);

    private static List<MemberPlan> GetLaterMembers(ScopePlan scope, int index)
        => scope.Parameters.Skip(index + 1).SelectMany(parameter => scope.GetMembers(parameter.Key)).ToList();

    private static string AllNull(IEnumerable<MemberPlan> members) => string.Join(" && ", members.Select(member => $"{member.Name} is null"));

    private static string AnySet(IEnumerable<MemberPlan> members) => string.Join(" || ", members.Select(member => $"{member.Name} is not null"));

    private static void WriteValue(CodeWriter writer, ScopePlan scope, ParameterModel parameter)
    {
        var local = scope.IsConditionTarget(parameter.Key) ? Local(parameter.Key) : null;
        switch (parameter)
        {
            case IntegerParameter integer:
                Write(writer, WriteMethod(integer.Width), GetIntegerValue(scope, integer), local,
                    integer.Width == 3 ? NameArgument(scope, integer) : null);
                break;
            case StructByteParameter structByte:
                Write(writer, "WriteByte", GetStructValue(scope, structByte), local);
                break;
            case BytesParameter bytes:
                var member = scope.FindMember(bytes.Key)!;
                var value = Unwrapped(member);
                writer.Line(bytes.Size is FixedSize fixedSize
                    ? $"ZWaveEncoding.WriteFixed(buffer, {value}.Span, {fixedSize.Length}, nameof({member.Name}));"
                    : $"ZWaveEncoding.WriteBytes(buffer, {value}.Span);");
                break;
            case GroupParameter group:
                writer.Line($"foreach (var entry in ZWaveEncoding.OrEmpty({scope.FindMember(group.Key)!.Name}))");
                writer.Open();
                writer.Line("entry.Encode(buffer);");
                writer.Close();
                break;
        }
    }

    private static string WriteMethod(int width) => width switch
    {
        1 => "WriteByte",
        2 => "WriteUInt16",
        3 => "WriteUInt24",
        _ => "WriteUInt32"
    };

    private static void Write(CodeWriter writer, string method, string value, string? local, string? name = null)
    {
        var nameArgument = name is null ? "" : ", " + name;
        if (local is null)
        {
            writer.Line($"ZWaveEncoding.{method}(buffer, {value}{nameArgument});");
            return;
        }

        writer.Line($"var {local} = {value};");
        writer.Line($"ZWaveEncoding.{method}(buffer, {local}{nameArgument});");
    }

    private static string Unwrapped(MemberPlan member) => member.IsNullable ? member.Name + ".GetValueOrDefault()" : member.Name;

    private static string GetIntegerValue(ScopePlan scope, IntegerParameter integer)
    {
        if (scope.FindMember(integer.Key) is { } member)
        {
            var value = Unwrapped(member);
            return member.IsInteger ? value : $"(byte){value}";
        }

        if (scope.GetSizedBy(integer.Key, 0xFF).Count > 0)
        {
            return $"ZWaveEncoding.Field({GetSizeValue(scope, integer.Key, 0xFF, integer.XmlName)}, 0xFF, 0, {CSharpText.Literal(integer.XmlName)})";
        }

        return integer.Width switch
        {
            1 => "(byte)0",
            2 => "(ushort)0",
            _ => "0u"
        };
    }

    private static string GetStructValue(ScopePlan scope, StructByteParameter structByte)
    {
        var terms = new List<string>();
        foreach (var field in structByte.Fields)
        {
            if (scope.FindMember(structByte.Key, field.Mask) is { } member)
            {
                terms.Add(GetFieldTerm(scope, structByte, field, member));
            }
            else if (field.Kind == FieldKind.Bits && scope.GetSizedBy(structByte.Key, field.Mask).Count > 0)
            {
                terms.Add($"ZWaveEncoding.Field({GetSizeValue(scope, structByte.Key, field.Mask, field.XmlName)}, {CSharpText.Hex(field.Mask)}, {field.Shift}, {CSharpText.Literal(field.XmlName)})");
            }
        }

        return Combine(terms);
    }

    // Below the version that added a field its bits stay 0, as for a parameter the version lacks, and a version with a
    // narrower mask rejects a value that does not fit it. A group entry is encoded without a version, so its fields never change.
    private static string GetFieldTerm(ScopePlan scope, StructByteParameter structByte, FieldModel field, MemberPlan member)
    {
        var value = Unwrapped(member);
        var lowestVersion = Math.Max(scope.BaseVersion, structByte.MinimumVersion);
        string term;
        if (field.Kind == FieldKind.Flag)
        {
            term = $"ZWaveEncoding.Flag({value}, {CSharpText.Hex(field.Mask)})";
        }
        else
        {
            var runs = field.GetMaskRuns();
            var mask = CSharpText.Hex(field.Mask);
            for (var index = runs.Count - 2; index >= 0 && runs[index + 1].Version > lowestVersion; index--)
            {
                mask = $"version < {runs[index + 1].Version} ? {CSharpText.Hex(runs[index].Mask)} : {mask}";
            }

            var cast = member.IsInteger ? "" : "(int)";
            term = $"ZWaveEncoding.Field({cast}{value}, {mask}, {field.Shift}, nameof({member.Name}))";
        }

        return field.MinimumVersion > lowestVersion ? $"(version < {field.MinimumVersion} ? (byte)0 : {term})" : term;
    }

    // Field and Flag return a byte, so a single term needs no cast.
    private static string Combine(List<string> terms) => terms switch
    {
        [] => "(byte)0",
        [var single] => single,
        _ => $"(byte)({string.Join(" | ", terms)})"
    };

    /// <summary>
    /// The value a size field stores: the length (or count) of the parameters it sizes, minus their size change. A sized
    /// parameter that a version lacks counts as absent, as the field held other bits (mostly reserved) in that version.
    /// </summary>
    private static string GetSizeValue(ScopePlan scope, int parameterKey, byte mask, string sizeFieldName)
    {
        var sized = scope.GetSizedBy(parameterKey, mask);
        var change = LayoutValidator.GetReferencedSize(sized[0])!.Change;
        var fieldVersion = Math.Max(scope.GetParameter(parameterKey).MinimumVersion, scope.BaseVersion);
        var members = sized.Select(parameter => scope.FindMember(parameter.Key)!).ToList();
        var length = members is [{ IsNullable: false } single]
            ? GetLength(single)
            : $"ZWaveEncoding.SharedLength(nameof({scope.TypeName}), {CSharpText.Literal(sizeFieldName)}, {string.Join(", ", members.Select(member => GetLength(member, fieldVersion)))})";
        return length + Change(-change);
    }

    private static string GetLength(MemberPlan member, byte fieldVersion)
        => member.Parameter.MinimumVersion > fieldVersion
            ? $"(version < {member.Parameter.MinimumVersion} ? -1 : {GetLength(member)})"
            : GetLength(member);

    private static string GetLength(MemberPlan member) => member.Parameter switch
    {
        GroupParameter => $"ZWaveEncoding.Count({member.Name})",
        _ when member.IsNullable => $"{member.Name}?.Length ?? -1",
        _ => $"{member.Name}.Length"
    };
}
