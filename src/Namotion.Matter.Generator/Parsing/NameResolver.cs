namespace Namotion.Matter.Generator.Parsing;

/// <summary>
/// Applies the naming rule and its overrides; a path is <c>Class.Element</c> or <c>Class.Element.Member</c> of matter.js
/// names. The wire name is matter.js's property name, the identifier is the property name with an upper case first letter.
/// </summary>
internal sealed class NameResolver(GeneratorOverrides overrides, IReadOnlyDictionary<string, string> propertyNames)
{
    public string GetIdentifier(string path, string name)
        => overrides.Identifiers.TryGetValue(path, out var identifier) ? identifier : MatterNames.ToIdentifier(GetPropertyName(name));

    public string GetIdentifier(string name) => MatterNames.ToIdentifier(GetPropertyName(name));

    public string GetWireName(string path, string name)
        => overrides.WireNames.TryGetValue(path, out var wireName) ? wireName : GetPropertyName(name);

    private string GetPropertyName(string name)
        => propertyNames.TryGetValue(name, out var propertyName) ? propertyName : MatterNames.ToPropertyName(name);
}
