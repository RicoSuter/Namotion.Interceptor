using Namotion.Matter.Generator.Model.Types;

namespace Namotion.Matter.Generator.Parsing.Resolution;

/// <summary>
/// Maps the <c>epoch-s</c> and <c>epoch-us</c> attributes and fields that <see cref="GeneratorOverrides.LocalTimes"/>
/// lists to the local time primitives; a path is <c>Class.Attribute</c> or <c>Class.Element.Field</c> of matter.js names.
/// </summary>
internal sealed class LocalTimeResolver(GeneratorOverrides overrides)
{
    private readonly HashSet<string> _localTimes = new(overrides.LocalTimes, StringComparer.Ordinal);
    private readonly HashSet<string> _matchedPaths = new(StringComparer.Ordinal);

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
    public void EnsureEveryEntryMatched()
    {
        var unmatched = _localTimes.Where(path => !_matchedPaths.Contains(path)).Order(StringComparer.Ordinal).ToArray();
        if (unmatched.Length > 0)
        {
            throw new InvalidDataException($"The local times {string.Join(", ", unmatched.Select(path => $"'{path}'"))} match no attribute or field of the data model.");
        }
    }
}
