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
        return target switch
        {
            null => $"The condition of '{parameter.XmlName}' references parameter {condition.ParameterKey}, which does not precede it.",
            { Condition: not null } => $"The condition of '{parameter.XmlName}' references the conditional parameter '{target.XmlName}'.",
            IntegerParameter { Width: 1 } or StructByteParameter => null,
            IntegerParameter when condition.Mask == 0xFF => null,
            _ => $"The condition of '{parameter.XmlName}' references '{target.XmlName}' with mask 0x{condition.Mask:X2}."
        };
    }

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
