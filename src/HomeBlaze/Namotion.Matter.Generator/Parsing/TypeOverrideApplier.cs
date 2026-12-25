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
    private const string GlobalsClassName = "Globals";

    private static readonly Dictionary<string, string[]> SecondsSources = new(StringComparer.Ordinal)
    {
        ["elapsed-s"] = ["uint32", "epoch-s"],
        ["elapsed-s16"] = ["uint16"],
        ["elapsed-s8"] = ["uint8"],
        ["offset-s16"] = ["int16"],
        ["offset-s32"] = ["int32"]
    };

    // The enum base type each declared type may become, so the enum keeps the field's width.
    private static readonly Dictionary<string, string> EnumBases = new(StringComparer.Ordinal)
    {
        ["enum8"] = "enum8",
        ["uint8"] = "enum8",
        ["enum16"] = "enum16",
        ["uint16"] = "enum16"
    };

    private readonly RawModel _raw;
    private readonly IReadOnlyDictionary<string, TypeOverride> _types;
    private readonly Dictionary<string, RawCluster> _clustersByClassName;
    private readonly Dictionary<string, string> _classNames;

    private TypeOverrideApplier(RawModel raw, GeneratorOverrides overrides, NameResolver names)
    {
        _raw = raw;
        _types = overrides.Types;
        _classNames = raw.Clusters.ToDictionary(cluster => cluster.Name, cluster => names.GetIdentifier(cluster.Name), StringComparer.Ordinal);
        _clustersByClassName = raw.Clusters.ToDictionary(cluster => _classNames[cluster.Name], StringComparer.Ordinal);
    }

    /// <exception cref="InvalidDataException">
    /// An override matches no element or several, a derived cluster restates an overridden element, the model's type is
    /// not the override's <c>from</c> type, or <c>to</c> cannot replace it.
    /// </exception>
    public static RawModel Apply(RawModel raw, GeneratorOverrides overrides, NameResolver names)
    {
        if (overrides.Types.Count == 0)
        {
            return raw;
        }

        var applier = new TypeOverrideApplier(raw, overrides, names);
        applier.Validate();
        return raw with
        {
            Clusters = raw.Clusters.Select(cluster => applier.Apply(applier._classNames[cluster.Name], cluster)).ToArray(),
            GlobalTypes = raw.GlobalTypes.Select(dataType => applier.Apply(GlobalsClassName, dataType)).ToArray(),
            GlobalAttributes = raw.GlobalAttributes.Select(attribute => applier.Apply(GlobalsClassName, attribute)).ToArray()
        };
    }

    private void Validate()
    {
        var elementCounts = CountTypedElements();
        OverrideMatching.EnsureMatched(_types.Keys, _types.Keys.Where(elementCounts.ContainsKey).ToHashSet(StringComparer.Ordinal), "type override", "attribute or field");
        foreach (var path in _types.Keys.Order(StringComparer.Ordinal))
        {
            if (elementCounts[path] > 1)
            {
                throw new InvalidDataException($"The type override '{path}' in overrides.json matches {elementCounts[path]} elements: a command, event or struct of the same name declares the field.");
            }

            var dot = path.IndexOf('.', StringComparison.Ordinal);
            if (!_clustersByClassName.TryGetValue(path[..dot], out var cluster))
            {
                continue;
            }

            foreach (var derived in GetDerived(cluster))
            {
                var derivedPath = _classNames[derived.Name] + path[dot..];
                if (elementCounts.ContainsKey(derivedPath) && !_types.ContainsKey(derivedPath))
                {
                    throw new InvalidDataException($"{derivedPath} restates the element of the type override '{path}' in overrides.json, which would not apply to it; override '{derivedPath}' too.");
                }
            }
        }
    }

    // Counts the attributes and fields that declare a type, by path; a restatement without type only refines conformance.
    private Dictionary<string, int> CountTypedElements()
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        void Count(string path) => counts[path] = counts.GetValueOrDefault(path) + 1;
        void CountFields(string elementPath, IEnumerable<RawField> fields)
        {
            foreach (var field in fields.Where(field => field.Type is not null))
            {
                Count($"{elementPath}.{field.Name}");
            }
        }

        void CountClass(string className, IEnumerable<RawAttribute> attributes, IEnumerable<RawDataType> dataTypes)
        {
            foreach (var attribute in attributes.Where(attribute => attribute.Type is not null))
            {
                Count($"{className}.{attribute.Name}");
            }

            foreach (var structType in dataTypes.OfType<RawStruct>())
            {
                CountFields($"{className}.{structType.Name}", structType.Fields);
            }
        }

        foreach (var cluster in _raw.Clusters)
        {
            var className = _classNames[cluster.Name];
            CountClass(className, cluster.Attributes, cluster.DataTypes);
            foreach (var command in cluster.Commands)
            {
                CountFields($"{className}.{command.Name}", command.Fields);
            }

            foreach (var @event in cluster.Events)
            {
                CountFields($"{className}.{@event.Name}", @event.Fields);
            }
        }

        CountClass(GlobalsClassName, _raw.GlobalAttributes, _raw.GlobalTypes);
        return counts;
    }

    private IEnumerable<RawCluster> GetDerived(RawCluster cluster)
    {
        foreach (var derived in _raw.Clusters.Where(candidate => candidate.BaseName == cluster.Name))
        {
            yield return derived;
            foreach (var further in GetDerived(derived))
            {
                yield return further;
            }
        }
    }

    private RawCluster Apply(string className, RawCluster cluster) => cluster with
    {
        DataTypes = cluster.DataTypes.Select(dataType => Apply(className, dataType)).ToArray(),
        Attributes = cluster.Attributes.Select(attribute => Apply(className, attribute)).ToArray(),
        Commands = cluster.Commands.Select(command => command with { Fields = Apply(className, $"{className}.{command.Name}", command.Fields) }).ToArray(),
        Events = cluster.Events.Select(@event => @event with { Fields = Apply(className, $"{className}.{@event.Name}", @event.Fields) }).ToArray()
    };

    private RawDataType Apply(string className, RawDataType dataType)
        => dataType is RawStruct structType ? structType with { Fields = Apply(className, $"{className}.{structType.Name}", structType.Fields) } : dataType;

    private RawAttribute Apply(string className, RawAttribute attribute)
    {
        var path = $"{className}.{attribute.Name}";
        return attribute.Type is not null && _types.TryGetValue(path, out var typeOverride)
            ? attribute with { Type = GetType(className, path, attribute.Type, typeOverride) }
            : attribute;
    }

    private RawField[] Apply(string className, string elementPath, IReadOnlyList<RawField> fields) => fields.Select(field =>
    {
        var path = $"{elementPath}.{field.Name}";
        return field.Type is not null && _types.TryGetValue(path, out var typeOverride)
            ? field with { Type = GetType(className, path, field.Type, typeOverride) }
            : field;
    }).ToArray();

    private string GetType(string className, string path, string type, TypeOverride typeOverride)
    {
        if (type != typeOverride.From)
        {
            throw new InvalidDataException($"{path}: the type override in overrides.json expects the type '{typeOverride.From}', but the model declares '{type}'.");
        }

        if (SecondsSources.TryGetValue(typeOverride.To, out var sources))
        {
            return sources.Contains(typeOverride.From, StringComparer.Ordinal)
                ? typeOverride.To
                : throw new InvalidDataException($"{path}: the type override in overrides.json cannot replace '{typeOverride.From}' with '{typeOverride.To}'.");
        }

        var enumType = FindEnum(className, typeOverride.To)
            ?? throw new InvalidDataException($"{path}: the type override '{typeOverride.To}' in overrides.json is neither a seconds type nor an enum of {className}, its bases or the globals.");
        return EnumBases.GetValueOrDefault(typeOverride.From) is { } enumBase && enumBase == enumType.Base
            ? typeOverride.To
            : throw new InvalidDataException($"{path}: the type override in overrides.json cannot replace '{typeOverride.From}' with '{typeOverride.To}', an {enumType.Base}.");
    }

    // The enum target resolves in the field's own cluster and its bases, then in the globals.
    private RawEnum? FindEnum(string className, string name)
    {
        for (var cluster = _clustersByClassName.GetValueOrDefault(className); cluster is not null; cluster = _raw.Clusters.FirstOrDefault(candidate => candidate.Name == cluster.BaseName))
        {
            if (cluster.DataTypes.FirstOrDefault(dataType => dataType.Name == name) is { } dataType)
            {
                return dataType as RawEnum;
            }
        }

        return _raw.GlobalTypes.FirstOrDefault(dataType => dataType.Name == name) as RawEnum;
    }
}
