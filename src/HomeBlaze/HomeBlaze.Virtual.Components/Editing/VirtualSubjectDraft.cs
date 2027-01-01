using System.Collections.Immutable;
using HomeBlaze.Virtual.Model;
using HomeBlaze.Virtual.Validation;

namespace HomeBlaze.Virtual.Components.Editing;

/// <summary>
/// An editable copy of the title and the entries of a virtual subject, applied to it on save, or of the entries of another
/// subject type with entries, such as an HTTP subject.
/// </summary>
internal sealed class VirtualSubjectDraft
{
    private readonly VirtualEntryRules _rules;

    private VirtualSubjectDraft(string? title, VirtualEntryRules rules, IReadOnlyList<HttpSourceDraft>? sources)
    {
        Title = title;
        _rules = rules;
        Sources = sources;
    }

    public string? Title { get; set; }

    public List<VirtualEntryDraft> Properties { get; } = [];

    /// <summary>The sources that JSON entries can read, which the owner of the draft edits; null for a subject type without them.</summary>
    public IReadOnlyList<HttpSourceDraft>? Sources { get; }

    /// <summary>Creates the draft of a virtual subject.</summary>
    public static VirtualSubjectDraft From(string? title, IReadOnlyDictionary<string, VirtualProperty>? properties) =>
        From(title, properties, VirtualSubject.EntryRules, sources: null);

    /// <summary>Creates the draft of the entries of a subject type with the given rules.</summary>
    /// <param name="title">The title of the subject.</param>
    /// <param name="properties">The entries.</param>
    /// <param name="rules">The rules of the subject type; their source names are replaced by those of <paramref name="sources"/>.</param>
    /// <param name="sources">The sources that JSON entries can read, or null for a subject type without them.</param>
    public static VirtualSubjectDraft From(
        string? title, IReadOnlyDictionary<string, VirtualProperty>? properties, VirtualEntryRules rules, IReadOnlyList<HttpSourceDraft>? sources)
    {
        var draft = new VirtualSubjectDraft(title, rules, sources);
        if (properties is not null)
        {
            foreach (var (name, property) in properties)
            {
                draft.Properties.Add(VirtualEntryDraft.From(name, property, isAttribute: false, parent: null, sources));
            }
        }

        return draft;
    }

    public void ApplyTo(VirtualSubject subject)
    {
        subject.Title = string.IsNullOrWhiteSpace(Title) ? null : Title.Trim();
        subject.Properties = ToProperties();
    }

    public Dictionary<string, VirtualProperty>? ToProperties() => VirtualEntryDraft.ToDictionary(Properties);

    /// <summary>Gets the issues of the draft; the parameters are those of <see cref="VirtualPropertyValidator.Validate"/>.</summary>
    public ImmutableArray<VirtualPropertyIssue> Validate(string? ownPath = null, IReadOnlyDictionary<string, VirtualEntries>? otherSubjects = null)
    {
        var issues = new List<VirtualPropertyIssue>();
        FindDuplicateNames(Properties, issues);
        var rules = Sources is null ? _rules : _rules with { SourceNames = Sources.Select(source => source.Name).ToHashSet(StringComparer.Ordinal) };
        issues.AddRange(VirtualPropertyValidator.Validate(new VirtualEntries(ToProperties(), rules), ownPath, otherSubjects));
        return [.. issues];
    }

    /// <summary>
    /// Adds a property to the dictionary that <paramref name="selected"/> is or is in, as a JSON item entry without a
    /// source; otherwise to the subject that holds it, or to the root: a JSON entry when there are sources, otherwise an
    /// expression.
    /// </summary>
    public VirtualEntryDraft AddProperty(VirtualEntryDraft? selected)
    {
        var owner = FindDictionary(selected) ?? FindSubject(selected);
        var siblings = owner?.Properties ?? Properties;
        var entry = CreateProperty(owner, UniqueName(siblings.Select(sibling => sibling.Name), "Property"));
        siblings.Add(entry);
        return entry;
    }

    /// <summary>
    /// Adds a dictionary with the only source, if there is one, an empty query and key, and an item entry <c>Value</c>, to
    /// the subject that holds <paramref name="selected"/> (never into a dictionary), or to the root.
    /// </summary>
    public VirtualEntryDraft AddDictionary(VirtualEntryDraft? selected)
    {
        var owner = FindSubject(selected);
        var siblings = owner?.Properties ?? Properties;
        var dictionary = new VirtualEntryDraft(UniqueName(siblings.Select(sibling => sibling.Name), "Dictionary"), VirtualEntryKind.Dictionary, isAttribute: false, owner)
        {
            Json = string.Empty,
            Key = string.Empty,
            Source = Sources is [var onlySource] ? onlySource : null
        };
        dictionary.Properties.Add(CreateProperty(dictionary, "Value"));
        siblings.Add(dictionary);
        return dictionary;
    }

    private VirtualEntryDraft CreateProperty(VirtualEntryDraft? owner, string name)
    {
        var entry = new VirtualEntryDraft(name, VirtualEntryKind.Expression, isAttribute: false, owner)
        {
            DataType = VirtualDataType.Number,
            IsState = true
        };

        // An item entry reads its item, so it is a JSON entry also while there are no sources.
        if (Sources is { Count: > 0 } || entry.IsItemEntry)
        {
            entry.SetKind(VirtualEntryKind.Json, Sources);
        }

        return entry;
    }

    /// <summary>Adds a nested subject to the subject that holds <paramref name="selected"/>, or to the root.</summary>
    public VirtualEntryDraft AddSubject(VirtualEntryDraft? selected)
    {
        var owner = FindSubject(selected);
        var siblings = owner?.Properties ?? Properties;
        var entry = new VirtualEntryDraft(UniqueName(siblings.Select(sibling => sibling.Name), "Group"), VirtualEntryKind.Subject, isAttribute: false, owner);
        siblings.Add(entry);
        return entry;
    }

    /// <summary>Adds a constant attribute to an expression or binding property.</summary>
    public VirtualEntryDraft AddAttribute(VirtualEntryDraft property)
    {
        var entry = new VirtualEntryDraft(UniqueName(property.Attributes.Select(attribute => attribute.Name), "Minimum"), VirtualEntryKind.Expression, isAttribute: true, property)
        {
            Expression = "0",
            DataType = VirtualDataType.Number
        };
        property.Attributes.Add(entry);
        return entry;
    }

    public void Remove(VirtualEntryDraft entry)
    {
        if (entry.Parent is not { } parent)
        {
            Properties.Remove(entry);
        }
        else if (entry.IsAttribute)
        {
            parent.Attributes.Remove(entry);
        }
        else
        {
            parent.Properties.Remove(entry);
        }
    }

    /// <summary>Finds the entry with the path, as the validator reports it.</summary>
    public VirtualEntryDraft? Find(string path) => Find(Properties, path);

    private static VirtualEntryDraft? Find(List<VirtualEntryDraft> entries, string path)
    {
        foreach (var entry in entries)
        {
            if (entry.GetPath() == path)
            {
                return entry;
            }

            var found = Find(entry.Properties, path) ?? Find(entry.Attributes, path);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>
    /// Finds the dictionary that <paramref name="selected"/> is, or is an item entry or an attribute of one in, without
    /// leaving its subject; null when there is none.
    /// </summary>
    public static VirtualEntryDraft? FindDictionary(VirtualEntryDraft? selected)
    {
        var current = selected;
        while (current is not null && current.Kind != VirtualEntryKind.Subject)
        {
            if (current.Kind == VirtualEntryKind.Dictionary)
            {
                return current;
            }

            current = current.Parent;
        }

        return null;
    }

    /// <summary>Finds the subject entry that entries added with <paramref name="selected"/> go into; null for the root.</summary>
    public static VirtualEntryDraft? FindSubject(VirtualEntryDraft? selected)
    {
        var current = selected;
        while (current is not null && current.Kind != VirtualEntryKind.Subject)
        {
            current = current.Parent;
        }

        return current;
    }

    /// <summary>Gets the base name, or the base name with the first number from 2 on that no name has.</summary>
    public static string UniqueName(IEnumerable<string> names, string baseName)
    {
        var taken = names.ToHashSet(StringComparer.Ordinal);
        var name = baseName;
        var number = 2;
        while (taken.Contains(name))
        {
            name = baseName + number;
            number++;
        }

        return name;
    }

    private static void FindDuplicateNames(List<VirtualEntryDraft> entries, List<VirtualPropertyIssue> issues)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            if (!names.Add(entry.Name))
            {
                issues.Add(new VirtualPropertyIssue(entry.GetPath(), VirtualIssueField.Name, "The name is used twice at this level."));
            }

            FindDuplicateNames(entry.Properties, issues);
            FindDuplicateNames(entry.Attributes, issues);
        }
    }
}
