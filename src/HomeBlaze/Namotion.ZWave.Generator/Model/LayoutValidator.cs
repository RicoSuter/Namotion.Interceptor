using System.Diagnostics.CodeAnalysis;

namespace Namotion.ZWave.Generator.Model;

/// <summary>
/// Checks that a layout can be decoded and encoded unambiguously, or returns the reason why not.
/// </summary>
internal static class LayoutValidator
{
    /// <summary>The base version of a group: every parameter of a group is required.</summary>
    public const byte GroupBaseVersion = byte.MaxValue;

    public static bool TryValidate(IReadOnlyList<ParameterModel> parameters, byte commandMinimumVersion, [NotNullWhen(false)] out string? reason)
    {
        reason = Validate(parameters, commandMinimumVersion, isGroup: false);
        return reason is null;
    }

    /// <summary>
    /// Gets whether a parameter may be absent: added after <paramref name="baseVersion"/>, or present only under a condition.
    /// </summary>
    public static bool IsOptional(ParameterModel parameter, byte baseVersion)
        => parameter.MinimumVersion > baseVersion || parameter.Condition is not null;

    public static int? GetFixedWidth(ParameterModel parameter) => parameter switch
    {
        IntegerParameter integer => integer.Width,
        StructByteParameter => 1,
        BytesParameter { Size: FixedSize size } => size.Length,
        _ => null
    };

    /// <summary>
    /// Gets the parameters whose size or count the given parameter (mask 0xFF) or field stores.
    /// </summary>
    public static IEnumerable<ParameterModel> GetSizedBy(IReadOnlyList<ParameterModel> parameters, int parameterKey, byte mask)
        => parameters.Where(parameter => GetReferencedSize(parameter) is { } size && size.ParameterKey == parameterKey && size.Mask == mask);

    public static ReferencedSize? GetReferencedSize(ParameterModel parameter) => parameter switch
    {
        BytesParameter { Size: ReferencedSize size } => size,
        GroupParameter { Count: ReferencedSize count } => count,
        _ => null
    };

    /// <summary>
    /// Gets why a condition with the given mask cannot be set when its target is encoded, or null when it can: the mask
    /// must be a flag of a byte of fields that is not reserved, or 0xFF for an integer that is not reserved or stores a size.
    /// </summary>
    public static string? FindConditionMaskProblem(IReadOnlyList<ParameterModel> parameters, ParameterModel target, byte mask) => target switch
    {
        IntegerParameter when mask != byte.MaxValue => "but an integer condition needs 0xFF",
        IntegerParameter integer => HasValue(integer, parameters) ? null : $"but '{target.XmlName}' is reserved and stores no size",
        StructByteParameter structByte => structByte.Fields.FirstOrDefault(field => field.Kind == FieldKind.Flag && field.Mask == mask) switch
        {
            null => $"which is no flag of '{target.XmlName}'",
            var flag => ZWaveNames.IsReserved(flag.XmlName) ? $"which is a reserved flag of '{target.XmlName}'" : null
        },
        _ => $"but '{target.XmlName}' is no integer or byte of fields"
    };

    private static string? Validate(IReadOnlyList<ParameterModel> parameters, byte baseVersion, bool isGroup)
    {
        var seenOptional = false;
        for (var index = 0; index < parameters.Count; index++)
        {
            var parameter = parameters[index];
            var isOptional = IsOptional(parameter, baseVersion);
            if (!isOptional && seenOptional)
            {
                return $"Required parameter '{parameter.XmlName}' follows an optional parameter.";
            }

            seenOptional |= isOptional;
            var reason = ValidateParameter(parameter, parameters, index, baseVersion, isGroup) ?? ValidateCondition(parameter, parameters, index, isGroup);
            if (reason is not null)
            {
                return reason;
            }
        }

        return ValidateSharedSizes(parameters);
    }

    private static string? ValidateParameter(ParameterModel parameter, IReadOnlyList<ParameterModel> parameters, int index, byte baseVersion, bool isGroup) => parameter switch
    {
        BytesParameter bytes => ValidateSize(bytes.Size, bytes.XmlName, parameters, index, baseVersion, isGroup),
        GroupParameter group => ValidateGroup(group, parameters, index, baseVersion),
        _ => null
    };

    private static string? ValidateGroup(GroupParameter group, IReadOnlyList<ParameterModel> parameters, int index, byte baseVersion)
    {
        // An entry without bytes would repeat forever, or a count would describe nothing.
        if (group.Parameters.Count == 0)
        {
            return $"Group '{group.XmlName}' has no parameters.";
        }

        if (group.Count is RestSize && index != parameters.Count - 1)
        {
            return $"Group '{group.XmlName}' repeats until the end of the payload but is not the last parameter.";
        }

        // Reading entries until the end of the payload finishes only when every entry consumes at least one byte.
        if (group.Count is RestSize && group.Parameters.Sum(parameter => GetFixedWidth(parameter) ?? 0) == 0)
        {
            return $"An entry of group '{group.XmlName}' may be empty, so it cannot repeat until the end of the payload.";
        }

        return ValidateSize(group.Count, group.XmlName, parameters, index, baseVersion, isGroup: false)
            ?? Validate(group.Parameters, GroupBaseVersion, isGroup: true);
    }

    private static string? ValidateSize(SizeSource size, string name, IReadOnlyList<ParameterModel> parameters, int index, byte baseVersion, bool isGroup)
    {
        switch (size)
        {
            case RestSize when isGroup:
                return $"'{name}' takes the rest of the payload inside a group.";
            case RestSize rest:
                var trailing = parameters.Skip(index + 1).ToList();
                if (trailing.Any(parameter => IsOptional(parameter, baseVersion) || GetFixedWidth(parameter) is null))
                {
                    return $"'{name}' takes the rest of the payload, but a parameter after it is optional or has no fixed width.";
                }

                var trailingWidth = trailing.Sum(parameter => GetFixedWidth(parameter)!.Value);
                return trailingWidth == -rest.Change ? null : $"'{name}' leaves {-rest.Change} bytes for the parameters after it, which take {trailingWidth}.";
            case ReferencedSize referenced:
                var target = parameters.Take(index).FirstOrDefault(parameter => parameter.Key == referenced.ParameterKey);
                return target switch
                {
                    null => $"The size of '{name}' references parameter {referenced.ParameterKey}, which does not precede it.",
                    IntegerParameter { Width: 1, Values.Count: 0, IsCommandClassReference: false } when referenced is { Mask: 0xFF, Shift: 0 } => null,
                    StructByteParameter structByte when structByte.Fields.Any(field => field.Kind == FieldKind.Bits && field.Mask == referenced.Mask && field.Shift == referenced.Shift) => null,
                    _ => $"The size of '{name}' references '{target.XmlName}' with mask 0x{referenced.Mask:X2}, which is no size field."
                };
            default:
                return null;
        }
    }

    private static string? ValidateCondition(ParameterModel parameter, IReadOnlyList<ParameterModel> parameters, int index, bool isGroup)
    {
        if (parameter.Condition is not { } condition)
        {
            return null;
        }

        if (isGroup)
        {
            return $"'{parameter.XmlName}' is conditional inside a group.";
        }

        var target = parameters.Take(index).FirstOrDefault(candidate => candidate.Key == condition.ParameterKey);
        if (target is null)
        {
            return $"The condition of '{parameter.XmlName}' references parameter {condition.ParameterKey}, which does not precede it.";
        }

        if (target.Condition is not null)
        {
            return $"The condition of '{parameter.XmlName}' references the conditional parameter '{target.XmlName}'.";
        }

        if (FindConditionMaskProblem(parameters, target, condition.Mask) is { } problem)
        {
            return $"The condition of '{parameter.XmlName}' has the mask 0x{condition.Mask:X2}, {problem}.";
        }

        return HasValueMember(parameter, parameters) ? null : $"The conditional parameter '{parameter.XmlName}' has no member that says whether it is present.";
    }

    // The encoder writes a conditional parameter when one of its members, or of the parameters whose size it stores, has
    // a value, so a reserved parameter that sizes nothing could never be written.
    private static bool HasValueMember(ParameterModel parameter, IReadOnlyList<ParameterModel> parameters) => parameter switch
    {
        IntegerParameter integer => HasValue(integer, parameters),
        StructByteParameter structByte => structByte.Fields.Any(field =>
            !ZWaveNames.IsReserved(field.XmlName) || (field.Kind == FieldKind.Bits && GetSizedBy(parameters, structByte.Key, field.Mask).Any())),
        _ => true
    };

    // An integer gets its value from its member, or from the parameters whose size it stores; a reserved one has no member.
    private static bool HasValue(IntegerParameter integer, IReadOnlyList<ParameterModel> parameters)
        => !ZWaveNames.IsReserved(integer.XmlName) || GetSizedBy(parameters, integer.Key, 0xFF).Any();

    // Several parameters may share one size field (Meter Value and Previous Meter Value); they must agree on the change.
    private static string? ValidateSharedSizes(IReadOnlyList<ParameterModel> parameters)
    {
        var conflict = parameters
            .Select(GetReferencedSize)
            .OfType<ReferencedSize>()
            .GroupBy(size => (size.ParameterKey, size.Mask))
            .FirstOrDefault(group => group.Select(size => size.Change).Distinct().Count() > 1);
        return conflict is null ? null : $"Parameters sharing the size field of parameter {conflict.Key.ParameterKey} disagree on the size change.";
    }
}
