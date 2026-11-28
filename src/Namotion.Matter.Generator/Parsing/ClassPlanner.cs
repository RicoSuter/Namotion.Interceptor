using Namotion.Matter.Generator.Model;

namespace Namotion.Matter.Generator.Parsing;

/// <summary>
/// Creates one class plan per cluster and decides which types each class declares. A cluster without ID is a base whose
/// class holds the types its derived clusters share.
/// </summary>
internal sealed class ClassPlanner
{
    private readonly Dictionary<string, RawCluster> _clustersByName;
    private readonly Dictionary<RawCluster, ClassPlan> _typePlans = new(ReferenceEqualityComparer.Instance);
    private readonly NameResolver _names;

    public ClassPlanner(IReadOnlyList<RawCluster> clusters, IReadOnlyList<RawDataType> globals, GeneratorOverrides overrides, NameResolver names)
    {
        _names = names;
        _clustersByName = clusters.ToDictionary(cluster => cluster.Name, StringComparer.Ordinal);
        Globals = new ClassPlan("Globals", "Globals", null, 0, Conformance.None, RawCluster.Empty("Globals", 0) with { DataTypes = globals }, null);
        foreach (var cluster in clusters)
        {
            GetTypePlan(cluster);
        }

        ApplyExclusions(overrides.ExcludedClusters);
        DeclareTypes(Globals);
        foreach (var plan in Plans)
        {
            DeclareTypes(plan);
        }
    }

    /// <summary>Gets the plans, each base before the plans deriving from it.</summary>
    public List<ClassPlan> Plans { get; } = [];

    public ClassPlan Globals { get; }

    private ClassPlan GetTypePlan(RawCluster cluster)
    {
        if (_typePlans.TryGetValue(cluster, out var existing))
        {
            return existing;
        }

        var basePlan = cluster.BaseName is null ? null : GetTypePlan(FindBase(cluster));
        var plan = new ClassPlan(_names.GetIdentifier(cluster.Name), cluster.Name, cluster.Id, cluster.Revision, Conformance.None, cluster, basePlan);
        Plans.Add(plan);
        _typePlans[cluster] = plan;
        return plan;
    }

    private RawCluster FindBase(RawCluster cluster)
        => _clustersByName.GetValueOrDefault(cluster.BaseName!) ?? throw new InvalidDataException($"The base cluster '{cluster.BaseName}' of '{cluster.Name}' does not exist.");

    private void ApplyExclusions(IReadOnlyList<string> excludedClusters)
    {
        foreach (var name in excludedClusters)
        {
            var plan = Plans.FirstOrDefault(plan => plan.Name == name)
                ?? throw new InvalidDataException($"The excluded cluster '{name}' does not exist.");
            plan.IsExcluded = true;
        }

        var derivedFromExcluded = Plans.FirstOrDefault(plan => !plan.IsExcluded && plan.Base is { IsExcluded: true });
        if (derivedFromExcluded is not null)
        {
            throw new InvalidDataException($"The cluster '{derivedFromExcluded.Name}' derives from the excluded cluster '{derivedFromExcluded.Base!.Name}'.");
        }
    }

    // Plans are ordered base first, so a base's declarations are complete when a derived plan compares against them.
    private void DeclareTypes(ClassPlan plan)
    {
        foreach (var dataType in plan.Own.DataTypes)
        {
            if (dataType is RawNumber number)
            {
                plan.Typedefs[number.Name] = number.Type;
            }
            else if (IsNewDeclaration(plan, dataType))
            {
                plan.Declared[dataType.Name] = dataType;
            }
        }

        if (plan.Base is not null)
        {
            RedeclareDependentStructs(plan);
        }
    }

    private bool IsNewDeclaration(ClassPlan plan, RawDataType dataType)
    {
        if (plan.Base is not null && !RawShapes.IsCompleteDefinition(dataType))
        {
            // A derived cluster restates a base type to refine its conformance or constraints: the base type applies.
            return false;
        }

        if (plan != Globals && Globals.Declared.TryGetValue(dataType.Name, out var global) && RawShapes.IsCoveredBy(dataType, global))
        {
            // Some clusters still restate a type the specification moved to the global types: the global type applies.
            // A different type of the same name, such as Mode Select's SemanticTagStruct, is the cluster's own.
            return false;
        }

        // A derived cluster's type equal to the base type of the same name reuses the base type.
        var inherited = plan.Base is null ? null : TypeResolver.FindInChain(plan.Base, dataType.Name)?.DataType;
        return inherited is null || !RawShapes.HaveSameShape(dataType, inherited);
    }

    // A base struct whose field refers to a type this class redeclares is redeclared here too, so the field gets this
    // class's type; repeated until no further struct refers to a redeclared one.
    private static void RedeclareDependentStructs(ClassPlan plan)
    {
        var baseStructs = plan.Base!.SelfAndBases()
            .SelectMany(basePlan => basePlan.Declared.Values)
            .OfType<RawStruct>()
            .DistinctBy(structType => structType.Name)
            .ToArray();
        bool changed;
        do
        {
            var dependent = baseStructs.Where(structType => !plan.Declared.ContainsKey(structType.Name) && structType.Fields.Any(field =>
                plan.Declared.ContainsKey(field.Type ?? "") || plan.Declared.ContainsKey(field.EntryType ?? ""))).ToArray();
            foreach (var structType in dependent)
            {
                plan.Declared[structType.Name] = structType;
            }

            changed = dependent.Length > 0;
        }
        while (changed);
    }
}
