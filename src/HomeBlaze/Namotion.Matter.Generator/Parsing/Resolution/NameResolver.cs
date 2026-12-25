namespace Namotion.Matter.Generator.Parsing.Resolution;

/// <summary>
/// Applies the naming rule and its overrides; a path is <c>Class.Element</c> or <c>Class.Element.Member</c> of matter.js
/// names. The wire name is matter.js's property name, the identifier is the property name with an upper case first letter.
/// </summary>
internal sealed class NameResolver(GeneratorOverrides overrides, IReadOnlyDictionary<string, string> propertyNames)
{
    private readonly HashSet<string> _matchedPaths = new(StringComparer.Ordinal);

    public string GetIdentifier(string path, string name)
    {
        if (overrides.Identifiers.TryGetValue(path, out var identifier))
        {
            _matchedPaths.Add(path);
            return identifier;
        }

        return MatterNames.ToIdentifier(GetWireName(name));
    }

    public string GetIdentifier(string name) => MatterNames.ToIdentifier(GetWireName(name));

    public string GetWireName(string name)
        => propertyNames.TryGetValue(name, out var propertyName) ? propertyName : MatterNames.ToPropertyName(name);

    /// <exception cref="InvalidDataException">An identifier override names no element of the data model.</exception>
    public void EnsureEveryOverrideMatched()
    {
        var unmatched = overrides.Identifiers.Keys.Where(path => !_matchedPaths.Contains(path)).Order(StringComparer.Ordinal).ToArray();
        if (unmatched.Length > 0)
        {
            throw new InvalidDataException($"The identifier overrides {string.Join(", ", unmatched.Select(path => $"'{path}'"))} match no element of the data model.");
        }
    }
}
