using Namotion.Matter.Generator.Model.Types;

namespace Namotion.Matter.Generator.Parsing.Resolution;

/// <summary>
/// Maps the <c>epoch-s</c> and <c>epoch-us</c> attributes and fields that <see cref="GeneratorOverrides.LocalTimes"/>
/// lists to the local time primitives; a path is <c>Class.Attribute</c> or <c>Class.Element.Field</c> of matter.js names.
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

    /// <exception cref="InvalidDataException">The path is listed but its type is not <c>epoch-s</c> or <c>epoch-us</c>.</exception>
    public TypeReference Apply(string path, TypeReference type)
    {
        if (!_localTimes.Contains(path))
        {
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

    /// <exception cref="InvalidDataException">A listed path names no attribute or field of the data model.</exception>
    public void EnsureEveryEntryMatched() => OverrideMatching.EnsureMatched(_localTimes, _matchedPaths, "local time", "attribute or field");
}
