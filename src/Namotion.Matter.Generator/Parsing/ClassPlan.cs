using Namotion.Matter.Generator.Model;

namespace Namotion.Matter.Generator.Parsing;

/// <summary>
/// A class to generate: a concrete cluster, a base cluster holding the types its derived clusters share, or the globals.
/// <see cref="Own"/> holds what the data model defines at this level; inherited definitions come from <see cref="Base"/>.
/// </summary>
internal sealed class ClassPlan(string name, string specificationName, uint? id, int revision, Conformance conformance, RawCluster own, ClassPlan? @base)
{
    public string Name { get; } = name;

    public string SpecificationName { get; } = specificationName;

    public uint? Id { get; } = id;

    public int Revision { get; } = revision;

    public Conformance Conformance { get; } = conformance;

    public RawCluster Own { get; } = own;

    public ClassPlan? Base { get; } = @base;

    public bool IsExcluded { get; set; }

    /// <summary>Gets the types this class declares, by specification name.</summary>
    public OrderedDictionary<string, RawDataType> Declared { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets the numeric type definitions of this class, by specification name.</summary>
    public Dictionary<string, string> Typedefs { get; } = new(StringComparer.Ordinal);

    public IEnumerable<ClassPlan> SelfAndBases()
    {
        for (var plan = this; plan is not null; plan = plan.Base)
        {
            yield return plan;
        }
    }

    public IReadOnlyList<RawFeature> GetFeatures() =>
        Merge(Base?.GetFeatures(), Own.Features, feature => feature.Bit, (inherited, own) => own);

    // An inherited element restated without a type or fields only refines the conformance.
    public IReadOnlyList<RawAttribute> GetAttributes() =>
        Merge(Base?.GetAttributes(), Own.Attributes, attribute => attribute.Id, (inherited, own) => own.Type is null
            ? inherited with { Conformance = Refine(inherited.Conformance, own.Conformance) }
            : own);

    // A request and its response can share an ID (Groups' AddGroup and AddGroupResponse), so the direction is part of the
    // key. matter.js states a restated command with its inherited fields, so the restatement replaces it.
    public IReadOnlyList<RawCommand> GetCommands() =>
        Merge(Base?.GetCommands(), Own.Commands, command => (command.Id, command.IsRequest), static (_, own) => own);

    public IReadOnlyList<RawEvent> GetEvents() =>
        Merge(Base?.GetEvents(), Own.Events, @event => @event.Id, (inherited, own) => own.Fields.Count == 0
            ? inherited with { Conformance = Refine(inherited.Conformance, own.Conformance) }
            : own);

    private static Conformance Refine(Conformance inherited, Conformance own) => own.Kind == ConformanceKind.None ? inherited : own;

    private static IReadOnlyList<T> Merge<T, TKey>(IReadOnlyList<T>? inherited, IReadOnlyList<T> own, Func<T, TKey> key, Func<T, T, T> combine)
        where TKey : notnull
    {
        var merged = new Dictionary<TKey, T>();
        foreach (var item in inherited ?? [])
        {
            merged[key(item)] = item;
        }

        foreach (var item in own)
        {
            merged[key(item)] = merged.TryGetValue(key(item), out var existing) ? combine(existing, item) : item;
        }

        return merged.Values.ToArray();
    }
}
