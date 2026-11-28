namespace Namotion.ZWave.Generator.Model;

/// <summary>
/// Applies the overrides while reading and fails when an entry matched nothing, so a renamed command in a newer zwave.xml cannot silently drop a fix.
/// </summary>
internal sealed class OverrideUsage(ZWaveGeneratorOverrides overrides)
{
    private readonly HashSet<string> _usedExclusions = new(StringComparer.Ordinal);
    private readonly HashSet<object> _usedEntries = new(ReferenceEqualityComparer.Instance);

    public bool IsExcluded(string commandClass)
    {
        if (!overrides.ExcludedCommandClasses.Contains(commandClass, StringComparer.Ordinal))
        {
            return false;
        }

        _usedExclusions.Add(commandClass);
        return true;
    }

    public string? FindOpaqueReason(string commandClass, string command)
    {
        var entry = overrides.OpaqueCommands.FirstOrDefault(candidate => candidate.CommandClass == commandClass && candidate.Command == command);
        if (entry is null)
        {
            return null;
        }

        _usedEntries.Add(entry);
        return entry.Reason;
    }

    public IReadOnlyList<ParameterModel> ApplyConditions(string commandClass, string command, IReadOnlyList<ParameterModel> parameters)
    {
        var result = parameters.ToList();
        foreach (var entry in overrides.ConditionalParameters.Where(candidate => candidate.CommandClass == commandClass && candidate.Command == command))
        {
            var index = result.FindIndex(parameter => parameter.XmlName == entry.Parameter);
            var target = result.FirstOrDefault(parameter => parameter.XmlName == entry.WhenParameter);
            if (index < 0 || target is null)
            {
                throw new InvalidDataException($"The conditional parameter override for {commandClass} {command} names a parameter that does not exist: '{entry.Parameter}' when '{entry.WhenParameter}'.");
            }

            if (result[index].Condition is not null)
            {
                throw new InvalidDataException($"{commandClass} {command} '{entry.Parameter}' already has a condition in zwave.xml; remove the override.");
            }

            var mask = entry.ParseMask();
            ThrowIfNoFlag(commandClass, command, entry.Parameter, target, mask);
            result[index] = result[index] with { Condition = new PresenceCondition(target.Key, mask) };
            _usedEntries.Add(entry);
        }

        return result;
    }

    // The encoder sets the condition through the member of the flag, or of the whole integer.
    private static void ThrowIfNoFlag(string commandClass, string command, string parameter, ParameterModel target, byte mask)
    {
        var prefix = $"The conditional parameter override for {commandClass} {command} '{parameter}' has the mask 0x{mask:X2}";
        switch (target)
        {
            case IntegerParameter when mask != byte.MaxValue:
                throw new InvalidDataException($"{prefix}, but an integer condition needs 0xFF.");
            case StructByteParameter structByte when !structByte.Fields.Any(field => field.Kind == FieldKind.Flag && field.Mask == mask):
                throw new InvalidDataException($"{prefix}, which is no flag of '{target.XmlName}'.");
            case BytesParameter or GroupParameter:
                throw new InvalidDataException($"{prefix}, but '{target.XmlName}' is no integer or byte of fields.");
        }
    }

    /// <summary>
    /// Fails when a conditional parameter override targets a command that is generated opaque, by an override, its layout or its validation.
    /// </summary>
    public void ThrowIfConditionalParameters(string commandClass, string command, string opaqueReason)
    {
        var entry = overrides.ConditionalParameters.FirstOrDefault(candidate => candidate.CommandClass == commandClass && candidate.Command == command);
        if (entry is not null)
        {
            throw new InvalidDataException($"The conditional parameter override for {commandClass} {command} '{entry.Parameter}' applies to an opaque command: {opaqueReason}");
        }
    }

    public void ThrowIfUnused()
    {
        var unused = overrides.ExcludedCommandClasses.Where(name => !_usedExclusions.Contains(name))
            .Concat(overrides.OpaqueCommands.Where(entry => !_usedEntries.Contains(entry)).Select(entry => $"{entry.CommandClass} {entry.Command}"))
            .Concat(overrides.ConditionalParameters.Where(entry => !_usedEntries.Contains(entry)).Select(entry => $"{entry.CommandClass} {entry.Command} {entry.Parameter}"))
            .ToArray();
        if (unused.Length > 0)
        {
            throw new InvalidDataException($"overrides.json has entries that match nothing in zwave.xml: {string.Join(", ", unused)}.");
        }
    }
}
