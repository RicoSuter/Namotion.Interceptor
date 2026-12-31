using Namotion.Matter.Generator.Model.Types;

namespace Namotion.Matter.Generator.Parsing.Resolution;

/// <summary>
/// Maps the <c>epoch-s</c> and <c>epoch-us</c> attributes and fields that <see cref="GeneratorOverrides.LocalTimes"/>
/// lists to the local time primitives; a path is <c>Class.Attribute</c> or <c>Class.Element.Field</c> of matter.js names.
/// An entry applies to the exact path only, so a derived class that inherits or restates a listed element needs its own
/// entry, as a type override does.
/// </summary>
internal sealed class LocalTimeResolver
{
    private readonly HashSet<string> _localTimes = new(StringComparer.Ordinal);
    private readonly HashSet<string> _matchedPaths = new(StringComparer.Ordinal);

    /// <exception cref="InvalidDataException">A local time is listed more than once.</exception>
    public LocalTimeResolver(GeneratorOverrides overrides)
    {
        foreach (var path in overrides.LocalTimes)
        {
            if (!_localTimes.Add(path))
            {
                throw new InvalidDataException($"The local time '{path}' occurs more than once in overrides.json.");
            }
        }
    }

    /// <param name="owner">The class whose name starts <paramref name="path"/>.</param>
    /// <param name="path">The path of the attribute or field.</param>
    /// <param name="type">The resolved type.</param>
    /// <exception cref="InvalidDataException">
    /// The path is listed but its type is not <c>epoch-s</c> or <c>epoch-us</c>, or it is not listed but the same element
    /// of a base class is.
    /// </exception>
    public TypeReference Apply(ClassPlan owner, string path, TypeReference type)
    {
        if (!_localTimes.Contains(path))
        {
            ThrowIfBaseIsListed(owner, path);
            return type;
        }

        _matchedPaths.Add(path);
        var primitive = type.Primitive switch
        {
            PrimitiveType.EpochSeconds => PrimitiveType.LocalEpochSeconds,
            PrimitiveType.EpochMicroseconds => PrimitiveType.LocalEpochMicroseconds,
            _ => throw new InvalidDataException($"{path} is listed as a local time but its type '{type.Name}' is not epoch-s or epoch-us.")
        };
        return type with { Primitive = primitive };
    }

    private void ThrowIfBaseIsListed(ClassPlan owner, string path)
    {
        var element = path[owner.Name.Length..];
        for (var basePlan = owner.Base; basePlan is not null; basePlan = basePlan.Base)
        {
            var basePath = basePlan.Name + element;
            if (_localTimes.Contains(basePath))
            {
                throw new InvalidDataException($"{path} inherits or restates the element of the local time '{basePath}' in overrides.json, which would not apply to it; list '{path}' too.");
            }
        }
    }

    /// <exception cref="InvalidDataException">A listed path names no attribute or field of the data model.</exception>
    public void EnsureEveryEntryMatched() => OverrideMatching.EnsureMatched(_localTimes, _matchedPaths, "local time", "attribute or field");
}
