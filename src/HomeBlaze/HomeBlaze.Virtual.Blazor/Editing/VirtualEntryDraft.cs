using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Metadata;
using HomeBlaze.History;
using HomeBlaze.Virtual.Model;

namespace HomeBlaze.Virtual.Blazor.Editing;

/// <summary>An editable copy of one entry of the properties of a virtual or HTTP subject.</summary>
internal sealed class VirtualEntryDraft
{
    public VirtualEntryDraft(string name, VirtualEntryKind kind, bool isAttribute, VirtualEntryDraft? parent)
    {
        Name = name;
        Kind = kind;
        IsAttribute = isAttribute;
        Parent = parent;
    }

    public string Name { get; set; }

    public VirtualEntryKind Kind { get; set; }

    /// <summary>The query of the key of a dictionary; the item entries of a dictionary are its <see cref="Properties"/>.</summary>
    public string? Key { get; set; }

    public bool IsAttribute { get; }

    public VirtualEntryDraft? Parent { get; }

    /// <summary>Whether the entry is an item entry of a dictionary, and not an attribute of one.</summary>
    public bool IsItemEntry => !IsAttribute && Parent?.Kind == VirtualEntryKind.Dictionary;

    /// <summary>The expression of an expression entry or of an integral, kept when the kind changes.</summary>
    public string? Expression { get; set; }

    public string? Path { get; set; }

    /// <summary>The query of a JSON entry, kept when the kind changes.</summary>
    public string? Json { get; set; }

    /// <summary>The source of a JSON entry, kept when the kind changes; see <see cref="HttpSourceDraft"/>.</summary>
    public HttpSourceDraft? Source { get; set; }

    /// <summary>How a JSON entry combines the values its query selects, kept when the kind changes; null for none.</summary>
    public VirtualAggregate? Aggregate { get; set; }

    public VirtualDataType? DataType { get; set; }

    public bool IsState { get; set; }

    public string? Title { get; set; }

    public StateUnit? Unit { get; set; }

    public int? Position { get; set; }

    public string? Category { get; set; }

    public bool IsCumulative { get; set; }

    public bool IsDiscrete { get; set; }

    public bool IsEstimated { get; set; }

    public List<VirtualEntryDraft> Properties { get; } = [];

    public List<VirtualEntryDraft> Attributes { get; } = [];

    /// <summary>
    /// The path in the tree, such as <c>Pv/Power@Maximum</c> or <c>Channels[*]/Snr</c> for an item entry, as the validator
    /// reports issues.
    /// </summary>
    public string GetPath()
    {
        if (Parent is null)
        {
            return Name;
        }

        if (IsAttribute)
        {
            return Parent.GetPath() + '@' + Name;
        }

        return Parent.GetPath() + (IsItemEntry ? "[*]/" : "/") + Name;
    }

    /// <summary>Creates the draft of an entry; one that is null in the configuration becomes an empty expression.</summary>
    /// <param name="name">The name of the entry.</param>
    /// <param name="property">The entry in the configuration.</param>
    /// <param name="isAttribute">Whether the entry is an attribute of <paramref name="parent"/>.</param>
    /// <param name="parent">The entry that holds it, or null at the root.</param>
    /// <param name="sources">The sources that a JSON entry refers to by name; a name that none has gets a draft of its own.</param>
    public static VirtualEntryDraft From(
        string name, VirtualProperty? property, bool isAttribute, VirtualEntryDraft? parent, IReadOnlyList<HttpSourceDraft>? sources = null)
    {
        property ??= new VirtualProperty();
        var entry = new VirtualEntryDraft(name, GetKind(property), isAttribute, parent)
        {
            Expression = property.Expression ?? property.Integral,
            Path = property.Path,
            Json = property.Json,
            Key = property.Key,
            Source = property.Source is { } sourceName
                ? sources?.FirstOrDefault(source => source.Name == sourceName) ?? new HttpSourceDraft(sourceName)
                : null,
            Aggregate = property.Aggregate,
            DataType = property.DataType
        };

        if (property.State is { } state)
        {
            entry.SetState(state);
        }

        // The items of a dictionary are the entries below it, as the properties are of a nested subject.
        if ((entry.Kind == VirtualEntryKind.Dictionary ? property.Items : property.Properties) is { } children)
        {
            foreach (var (childName, child) in children)
            {
                entry.Properties.Add(From(childName, child, isAttribute: false, entry, sources));
            }
        }

        if (property.Attributes is { } attributes)
        {
            foreach (var (attributeName, attribute) in attributes)
            {
                entry.Attributes.Add(From(attributeName, attribute, isAttribute: true, entry, sources));
            }
        }

        return entry;
    }

    public VirtualProperty ToProperty()
    {
        if (Kind == VirtualEntryKind.Subject)
        {
            return new VirtualProperty { Properties = ToDictionary(Properties) ?? new Dictionary<string, VirtualProperty>() };
        }

        if (Kind == VirtualEntryKind.Dictionary)
        {
            return new VirtualProperty
            {
                Json = Json ?? string.Empty,
                Source = Source?.Name,
                Key = Key ?? string.Empty,
                Items = ToDictionary(Properties) ?? new Dictionary<string, VirtualProperty>()
            };
        }

        return WithValueSource(new VirtualProperty
        {
            DataType = DataType,
            State = IsState ? ToState() : null,
            Attributes = ToDictionary(Attributes)
        });
    }

    // Sets where the value comes from, by the kind; the fields of the other kinds stay in the draft only.
    private VirtualProperty WithValueSource(VirtualProperty property) => Kind switch
    {
        VirtualEntryKind.Expression => property with { Expression = Expression ?? string.Empty },
        VirtualEntryKind.Binding => property with { Path = Path ?? string.Empty },
        VirtualEntryKind.Integral => property with { Integral = Expression ?? string.Empty },
        _ => WithJson(property)
    };

    // An item entry queries the item of its dictionary, so it has no source of its own, whatever the configuration says.
    private VirtualProperty WithJson(VirtualProperty property) =>
        property with { Json = Json ?? string.Empty, Source = IsItemEntry ? null : Source?.Name, Aggregate = Aggregate };

    /// <summary>
    /// Changes what the entry is. A JSON entry without a source gets the only one of <paramref name="sources"/>, when
    /// there is exactly one, unless it is an item entry. An integral gets what it needs: the data type, cumulative state
    /// and a unit, which is the one of a power added up over time, such as <c>WattHour</c> for <c>Watt</c>, and
    /// <c>WattHour</c> when there is none.
    /// </summary>
    public void SetKind(VirtualEntryKind kind, IReadOnlyList<HttpSourceDraft>? sources = null)
    {
        Kind = kind;
        if (kind == VirtualEntryKind.Json && Source is null && !IsItemEntry && sources is [var onlySource])
        {
            Source = onlySource;
        }

        if (kind == VirtualEntryKind.Integral)
        {
            DataType = VirtualDataType.Number;
            IsState = true;
            IsCumulative = true;
            Unit = HistoryIntegralUnits.TryGetIntegralUnit(Unit ?? StateUnit.Watt, out var integralUnit) ? integralUnit : Unit;
        }
    }

    /// <summary>
    /// Takes over the data type of a binding target, and its state with its unit and, unless the entry has one, its
    /// title; a target without state clears the unit.
    /// </summary>
    public void TakeOver(Type targetType, StateMetadata? state)
    {
        if (VirtualDataTypes.TryGetDataType(targetType, out var dataType))
        {
            DataType = dataType;
        }

        if (state is null)
        {
            Unit = null;
            return;
        }

        IsState = true;
        Unit = state.Unit == StateUnit.Default ? null : state.Unit;
        if (string.IsNullOrWhiteSpace(Title))
        {
            Title = state.Title;
        }
    }

    // The first of entries with the same name wins; the draft reports the others.
    public static Dictionary<string, VirtualProperty>? ToDictionary(List<VirtualEntryDraft> entries)
    {
        if (entries.Count == 0)
        {
            return null;
        }

        var dictionary = new Dictionary<string, VirtualProperty>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            dictionary.TryAdd(entry.Name, entry.ToProperty());
        }

        return dictionary;
    }

    private static VirtualEntryKind GetKind(VirtualProperty property)
    {
        if (property.Properties is not null)
        {
            return VirtualEntryKind.Subject;
        }

        if (property.Integral is not null)
        {
            return VirtualEntryKind.Integral;
        }

        if (property.Items is not null)
        {
            return VirtualEntryKind.Dictionary;
        }

        if (property.Json is not null)
        {
            return VirtualEntryKind.Json;
        }

        return property.Path is not null ? VirtualEntryKind.Binding : VirtualEntryKind.Expression;
    }

    private void SetState(VirtualState state)
    {
        IsState = true;
        Title = state.Title;
        Unit = state.Unit;
        Position = state.Position;
        Category = state.Category;
        IsCumulative = state.IsCumulative == true;
        IsDiscrete = state.IsDiscrete == true;
        IsEstimated = state.IsEstimated == true;
    }

    private VirtualState ToState() => new()
    {
        Title = string.IsNullOrWhiteSpace(Title) ? null : Title.Trim(),
        Unit = Unit is null or StateUnit.Default ? null : Unit,
        Position = Position,
        Category = string.IsNullOrWhiteSpace(Category) ? null : Category.Trim(),
        IsCumulative = IsCumulative ? true : null,
        IsDiscrete = IsDiscrete ? true : null,
        IsEstimated = IsEstimated ? true : null
    };
}
