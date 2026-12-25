using Namotion.Matter.Generator.Parsing.Raw;
using Namotion.Matter.Generator.Parsing.Raw.DataTypes;
using Namotion.Matter.Generator.Parsing.Resolution;

namespace Namotion.Matter.Generator.Parsing;

/// <summary>
/// Replaces the raw type names that <see cref="GeneratorOverrides.Types"/> overrides, before inheritance is resolved, so
/// that a derived cluster resolves an inherited overridden field in its own scope. A path is <c>Class.Attribute</c> or
/// <c>Class.Element.Field</c>, where <c>Class</c> is the generated class name.
/// </summary>
internal sealed class TypeOverrideApplier
{
    private static readonly Dictionary<string, string[]> AllowedSources = new(StringComparer.Ordinal)
    {
        ["elapsed-s"] = ["uint32", "epoch-s"],
        ["elapsed-s16"] = ["uint16"],
        ["elapsed-s8"] = ["uint8"],
        ["offset-s16"] = ["int16"],
        ["offset-s32"] = ["int32"]
    };

    private static readonly string[] EnumSources = ["enum8", "enum16", "uint8", "uint16"];

    private readonly IReadOnlyDictionary<string, TypeOverride> _types;
    private readonly HashSet<string> _enumNames;
    private readonly HashSet<string> _matchedPaths = new(StringComparer.Ordinal);

    private TypeOverrideApplier(RawModel raw, GeneratorOverrides overrides)
    {
        _types = overrides.Types;
        _enumNames = raw.Clusters.SelectMany(cluster => cluster.DataTypes).Concat(raw.GlobalTypes)
            .OfType<RawEnum>()
            .Select(enumType => enumType.Name)
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <exception cref="InvalidDataException">An override matches nothing, the model's type is not its <c>from</c> type, or <c>to</c> cannot replace it.</exception>
    public static RawModel Apply(RawModel raw, GeneratorOverrides overrides, NameResolver names)
    {
        if (overrides.Types.Count == 0)
        {
            return raw;
        }

        var applier = new TypeOverrideApplier(raw, overrides);
        var result = raw with
        {
            Clusters = raw.Clusters.Select(cluster => applier.Apply(names.GetIdentifier(cluster.Name), cluster)).ToArray(),
            GlobalTypes = raw.GlobalTypes.Select(dataType => applier.Apply("Globals", dataType)).ToArray(),
            GlobalAttributes = raw.GlobalAttributes.Select(attribute => applier.Apply("Globals", attribute)).ToArray()
        };
        OverrideMatching.EnsureMatched(overrides.Types.Keys, applier._matchedPaths, "type override", "attribute or field");
        return result;
    }

    private RawCluster Apply(string className, RawCluster cluster) => cluster with
    {
        DataTypes = cluster.DataTypes.Select(dataType => Apply(className, dataType)).ToArray(),
        Attributes = cluster.Attributes.Select(attribute => Apply(className, attribute)).ToArray(),
        Commands = cluster.Commands.Select(command => command with { Fields = Apply($"{className}.{command.Name}", command.Fields) }).ToArray(),
        Events = cluster.Events.Select(@event => @event with { Fields = Apply($"{className}.{@event.Name}", @event.Fields) }).ToArray()
    };

    private RawDataType Apply(string className, RawDataType dataType)
        => dataType is RawStruct structType ? structType with { Fields = Apply($"{className}.{structType.Name}", structType.Fields) } : dataType;

    private RawAttribute Apply(string className, RawAttribute attribute)
    {
        var path = $"{className}.{attribute.Name}";
        return _types.TryGetValue(path, out var typeOverride) ? attribute with { Type = GetType(path, attribute.Type, typeOverride) } : attribute;
    }

    private RawField[] Apply(string elementPath, IReadOnlyList<RawField> fields) => fields.Select(field =>
    {
        var path = $"{elementPath}.{field.Name}";
        return _types.TryGetValue(path, out var typeOverride) ? field with { Type = GetType(path, field.Type, typeOverride) } : field;
    }).ToArray();

    private string GetType(string path, string? type, TypeOverride typeOverride)
    {
        _matchedPaths.Add(path);
        if (type != typeOverride.From)
        {
            throw new InvalidDataException($"{path}: the type override in overrides.json expects the type '{typeOverride.From}', but the model declares '{type}'.");
        }

        var sources = AllowedSources.GetValueOrDefault(typeOverride.To) ?? (_enumNames.Contains(typeOverride.To) ? EnumSources : null)
            ?? throw new InvalidDataException($"{path}: the type override '{typeOverride.To}' in overrides.json is neither a seconds type nor an enum.");
        return sources.Contains(typeOverride.From, StringComparer.Ordinal)
            ? typeOverride.To
            : throw new InvalidDataException($"{path}: the type override in overrides.json cannot replace '{typeOverride.From}' with '{typeOverride.To}'.");
    }
}
