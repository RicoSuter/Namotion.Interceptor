namespace Namotion.ZWave.Generator.Model;

/// <summary>
/// Applies the overrides while reading and fails when an entry matched nothing, so a renamed command in a newer zwave.xml cannot silently drop a fix.
/// </summary>
internal sealed class OverrideUsage(ZWaveGeneratorOverrides overrides)
{
    private readonly HashSet<string> _usedExclusions = new(StringComparer.Ordinal);
    private readonly HashSet<string> _usedValueReportExclusions = new(StringComparer.Ordinal);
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

    /// <summary>Gets whether the reports of the command class carry values, which valueReportExcludedCommandClasses denies.</summary>
    public bool HasValueReports(string commandClass)
    {
        if (!overrides.ValueReportExcludedCommandClasses.Contains(commandClass, StringComparer.Ordinal))
        {
            return true;
        }

        _usedValueReportExclusions.Add(commandClass);
        return false;
    }

    /// <summary>Gets whether valueReportExcludedCommands denies the report values although its command class has them.</summary>
    public bool IsValueReportExcluded(string commandClass, string command)
    {
        var entry = overrides.ValueReportExcludedCommands.FirstOrDefault(candidate => candidate.CommandClass == commandClass && candidate.Command == command);
        if (entry is null)
        {
            return false;
        }

        _usedEntries.Add(entry);
        return true;
    }

    /// <summary>Gets the corrected keys of a value report, or null when the rule of the matching Get decides them.</summary>
    public IReadOnlyList<string>? FindValueReportKeys(string commandClass, string command)
    {
        var entry = overrides.ValueReportKeys.FirstOrDefault(candidate => candidate.CommandClass == commandClass && candidate.Command == command);
        if (entry is null)
        {
            return null;
        }

        _usedEntries.Add(entry);
        return entry.Keys;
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
            ThrowIfInvalid(commandClass, command, entry.Parameter, result, target, mask);
            result[index] = result[index] with { Condition = new PresenceCondition(target.Key, mask) };
            _usedEntries.Add(entry);
        }

        return result;
    }

    // An invalid condition in zwave.xml makes its command opaque, but one in overrides.json is a mistake in that file.
    private static void ThrowIfInvalid(string commandClass, string command, string parameter, IReadOnlyList<ParameterModel> parameters, ParameterModel target, byte mask)
    {
        if (LayoutValidator.FindConditionMaskProblem(parameters, target, mask) is { } problem)
        {
            throw new InvalidDataException($"The conditional parameter override for {commandClass} {command} '{parameter}' has the mask 0x{mask:X2}, {problem}.");
        }
    }

    /// <summary>
    /// Gives the byte parameters that a named values override names, also those in groups, its values.
    /// </summary>
    /// <exception cref="InvalidDataException">A named parameter is no byte or already has named values in zwave.xml.</exception>
    public IReadOnlyList<ParameterModel> ApplyNamedValues(string commandClass, string command, IReadOnlyList<ParameterModel> parameters)
    {
        var entries = overrides.NamedValues.Where(candidate => candidate.CommandClass == commandClass).ToList();
        return entries.Count == 0 ? parameters : ApplyNamedValues(entries, command, parameters);
    }

    private List<ParameterModel> ApplyNamedValues(List<NamedValuesOverride> entries, string command, IReadOnlyList<ParameterModel> parameters)
        => parameters.Select(parameter => parameter switch
        {
            GroupParameter group => group with { Parameters = ApplyNamedValues(entries, command, group.Parameters) },
            _ when entries.Find(entry => entry.Parameter == parameter.XmlName) is { } entry => WithNamedValues(entry, command, parameter),
            _ => parameter
        }).ToList();

    private IntegerParameter WithNamedValues(NamedValuesOverride entry, string command, ParameterModel parameter)
    {
        if (parameter is not IntegerParameter { Width: 1, Values.Count: 0 } integer)
        {
            throw new InvalidDataException($"The named values override for {entry.CommandClass} {command} '{entry.Parameter}' needs a byte parameter without named values in zwave.xml.");
        }

        _usedEntries.Add(entry);
        return integer with { Values = entry.Values.Select((name, value) => new NamedValue(name, (byte)value)).ToList() };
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
            .Concat(overrides.ValueReportExcludedCommandClasses.Where(name => !_usedValueReportExclusions.Contains(name)))
            .Concat(overrides.ValueReportKeys.Where(entry => !_usedEntries.Contains(entry)).Select(entry => $"{entry.CommandClass} {entry.Command}"))
            .Concat(overrides.ValueReportExcludedCommands.Where(entry => !_usedEntries.Contains(entry)).Select(entry => $"{entry.CommandClass} {entry.Command}"))
            .Concat(overrides.NamedValues.Where(entry => !_usedEntries.Contains(entry)).Select(entry => $"{entry.CommandClass} '{entry.Parameter}'"))
            .ToArray();
        if (unused.Length > 0)
        {
            throw new InvalidDataException($"overrides.json has entries that match nothing in zwave.xml: {string.Join(", ", unused)}.");
        }
    }
}
