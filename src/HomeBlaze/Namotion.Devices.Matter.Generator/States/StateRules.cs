using Namotion.Matter.Generator.Model;
using Namotion.Matter.Generator.Model.Types;
using ListedAttribute = (string Cluster, string QualifiedName, Namotion.Matter.Generator.Model.Types.TypeReference Type);

namespace Namotion.Devices.Matter.Generator.States;

/// <summary>
/// Decides which generated attributes are state and with which flags, from the type rules and the lists of
/// <c>states.json</c>, and holds the <see cref="Units"/>. The code writer and the tests use it as the one place of these
/// rules, which the generator's README describes.
/// </summary>
public sealed class StateRules
{
    private static readonly HashSet<PrimitiveType> NumericPrimitives =
    [
        PrimitiveType.UInt8, PrimitiveType.UInt16, PrimitiveType.UInt32, PrimitiveType.UInt64, PrimitiveType.Int8, PrimitiveType.Int16,
        PrimitiveType.Int32, PrimitiveType.Int64, PrimitiveType.Single, PrimitiveType.Double
    ];

    private readonly HashSet<string> _excludedClusters;
    private readonly HashSet<string> _includedAttributes;
    private readonly HashSet<string> _excludedAttributes;
    private readonly HashSet<string> _notHistorized;
    private readonly HashSet<string> _cumulative;

    /// <summary>Creates the rules for the clusters and checks the lists against them.</summary>
    /// <exception cref="InvalidDataException">An entry names nothing, repeats, contradicts another entry or applies to an attribute that is no state.</exception>
    public StateRules(IReadOnlyList<ClusterDefinition> clusters, StateLists lists)
    {
        Units = new UnitRules(clusters, lists);
        _excludedClusters = ToSet("excludedClusters", lists.ExcludedClusters);
        (_includedAttributes, _excludedAttributes) = ToDisjointSets(lists);
        _notHistorized = ToSet("notHistorized", lists.NotHistorized);
        _cumulative = ToSet("cumulative", lists.Cumulative);
        Validate(clusters);
    }

    /// <summary>Gets the units of attributes and command fields, which apply whether an attribute is state or not.</summary>
    public UnitRules Units { get; }

    /// <summary>Gets how an attribute is state, or null when its property gets no <c>[State]</c>.</summary>
    public StateInfo? Classify(ClusterDefinition cluster, AttributeDefinition attribute)
    {
        var name = $"{cluster.Name}.{attribute.Name}";
        if (!IsState((cluster.Name, name, attribute.Type)))
        {
            return null;
        }

        var type = attribute.Type;
        var isDiscrete = type.Kind is TypeKind.Enum or TypeKind.Bitmap || type is { Kind: TypeKind.Primitive, Primitive: PrimitiveType.Boolean };
        return new StateInfo(Units.GetConversion(cluster, attribute), isDiscrete, _cumulative.Contains(name), !_notHistorized.Contains(name));
    }

    private bool IsState(ListedAttribute attribute) => IsStateByTypeAndCluster(attribute) && !_excludedAttributes.Contains(attribute.QualifiedName);

    private bool IsStateByTypeAndCluster(ListedAttribute attribute)
        => !IsBytes(attribute.Type) && (!_excludedClusters.Contains(attribute.Cluster) || _includedAttributes.Contains(attribute.QualifiedName));

    private static bool IsBytes(TypeReference type)
        => type is { Kind: TypeKind.Primitive, Primitive: PrimitiveType.Bytes } or { Kind: TypeKind.List, EntryType: { Kind: TypeKind.Primitive, Primitive: PrimitiveType.Bytes } };

    private static HashSet<string> ToSet(string listName, IReadOnlyList<string> entries)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            if (!set.Add(entry))
            {
                throw new InvalidDataException($"The entry '{entry}' appears twice in {listName}.");
            }
        }

        return set;
    }

    private static (HashSet<string> Included, HashSet<string> Excluded) ToDisjointSets(StateLists lists)
    {
        var included = ToSet("includedAttributes", lists.IncludedAttributes);
        var excluded = ToSet("excludedAttributes", lists.ExcludedAttributes);
        var both = included.FirstOrDefault(excluded.Contains);
        return both is null
            ? (included, excluded)
            : throw new InvalidDataException($"The entry '{both}' appears in both includedAttributes and excludedAttributes.");
    }

    private void Validate(IReadOnlyList<ClusterDefinition> clusters)
    {
        var missingCluster = _excludedClusters.FirstOrDefault(name => clusters.All(cluster => cluster.Name != name));
        if (missingCluster is not null)
        {
            throw new InvalidDataException($"The excluded cluster '{missingCluster}' does not exist.");
        }

        var attributes = clusters
            .SelectMany(cluster => cluster.Attributes.Select(attribute => (Cluster: cluster.Name, QualifiedName: $"{cluster.Name}.{attribute.Name}", attribute.Type)))
            .ToDictionary(attribute => attribute.QualifiedName, StringComparer.Ordinal);
        Check(attributes, "includedAttributes", _includedAttributes, GetIncludedError);
        Check(attributes, "excludedAttributes", _excludedAttributes, attribute => IsStateByTypeAndCluster(attribute) ? null : "is no state even without the entry");
        Check(attributes, "notHistorized", _notHistorized, attribute => IsState(attribute) ? null : "is no state");
        Check(attributes, "cumulative", _cumulative, attribute => IsState(attribute) && IsNumeric(attribute.Type) ? null : "is not a numeric state attribute");
    }

    private string? GetIncludedError(ListedAttribute attribute)
    {
        if (!_excludedClusters.Contains(attribute.Cluster))
        {
            return "is of a cluster that is not excluded";
        }

        return IsBytes(attribute.Type) ? "is a byte string, which is never state" : null;
    }

    private static bool IsNumeric(TypeReference type) => type.Kind == TypeKind.Primitive && NumericPrimitives.Contains(type.Primitive);

    private static void Check(
        Dictionary<string, ListedAttribute> attributes, string listName, IEnumerable<string> entries, Func<ListedAttribute, string?> getError)
    {
        foreach (var name in entries)
        {
            if (!attributes.TryGetValue(name, out var attribute))
            {
                throw new InvalidDataException($"The {listName} entry '{name}' names no attribute.");
            }

            if (getError(attribute) is { } error)
            {
                throw new InvalidDataException($"The {listName} entry '{name}' {error}.");
            }
        }
    }
}
