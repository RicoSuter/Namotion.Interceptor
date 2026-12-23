using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using HomeBlaze.Abstractions;
using HomeBlaze.Services;
using HomeBlaze.Virtual.Dictionaries;
using HomeBlaze.Virtual.Model;
using HomeBlaze.Virtual.Runtime;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Virtual.Validation;

/// <summary>Checks the entries of a subject that has virtual properties; the editor and the runtime use the same rules.</summary>
public static class VirtualPropertyValidator
{
    private const string CycleMessage = "The entry reads itself through other entries.";
    internal const string NameMessage = "A name has letters, digits and underscores only and does not start with a digit.";

    // A much longer chain can overflow a small thread stack when a source changes, as each entry recalculates the
    // entries that read it; 64 leaves a wide margin.
    private const int MaximumChainLength = 64;

    // The editor passes the same dictionary on every keystroke, so its entries are parsed once and released with it.
    private static readonly ConditionalWeakTable<IReadOnlyDictionary<string, VirtualEntries>, Dictionary<string, GraphEntry>> OtherSubjectGraphs = [];

    /// <summary>
    /// Gets the issues of a tree: each invalid entry, without the entries below it, and each entry that reads itself
    /// through other entries of the same subject or, with <paramref name="ownPath"/> and
    /// <paramref name="otherSubjects"/>, through entries of other subjects.
    /// </summary>
    /// <param name="entries">The entries of the subject with the rules of its subject type.</param>
    /// <param name="ownPath">The canonical path of the subject, to follow absolute paths into it; null when it has none.</param>
    /// <param name="otherSubjects">The entries of the other subjects by their canonical paths; see <see cref="GetOtherSubjects"/>.</param>
    /// <remarks>
    /// The entries of <paramref name="otherSubjects"/> are read on the first call with that dictionary and reused on
    /// later calls with the same instance, so pass a new dictionary instead of changing one that was passed.
    /// </remarks>
    public static ImmutableArray<VirtualPropertyIssue> Validate(
        VirtualEntries entries,
        string? ownPath = null,
        IReadOnlyDictionary<string, VirtualEntries>? otherSubjects = null) =>
        Validate(entries, ownPath, otherSubjects, out _);

    /// <summary>
    /// Gets the entries of the other virtual and HTTP subjects in the graph of <paramref name="subject"/> by their
    /// canonical paths, to find cycles across subjects with <see cref="Validate(VirtualEntries, string?, IReadOnlyDictionary{string, VirtualEntries}?)"/>.
    /// Empty while the subject is in no graph.
    /// </summary>
    public static IReadOnlyDictionary<string, VirtualEntries> GetOtherSubjects(IInterceptorSubject subject, SubjectPathResolver resolver)
    {
        var subjects = new Dictionary<string, VirtualEntries>(StringComparer.Ordinal);
        if (subject.Context.TryGetService<ISubjectRegistry>() is { } registry)
        {
            foreach (var known in registry.KnownSubjects.Keys)
            {
                if (known is IVirtualEntryOwner other && !ReferenceEquals(other, subject) &&
                    resolver.GetPath(other, PathStyle.Canonical) is { } path)
                {
                    subjects[path] = other.GetEntries();
                }
            }
        }

        return subjects;
    }

    /// <summary>
    /// Gets the issues of a tree and the paths of the entries to skip. An entry whose name is no identifier is not among
    /// them, as its path can equal the path of a valid entry, such as <c>Pv/Good</c>; it is skipped by its name instead.
    /// </summary>
    internal static ImmutableArray<VirtualPropertyIssue> Validate(
        VirtualEntries entries, string? ownPath,
        IReadOnlyDictionary<string, VirtualEntries>? otherSubjects, out ImmutableHashSet<string> rejected)
    {
        var findings = new Findings(entries.Rules);
        var issues = findings.Issues;
        var rejectedPaths = findings.Rejected;
        var computed = findings.Computed;
        Walk(entries.Properties, VirtualEntryPlace.Root, parentPath: null, level: [], findings);
        var graph = new Dictionary<string, GraphEntry>(StringComparer.Ordinal);
        AddEntries(graph, ownPath, computed);
        foreach (var (path, _) in FindCycles(graph, otherGraph: null, computed, ownPath))
        {
            issues.Add(new VirtualPropertyIssue(path, VirtualIssueField.Value, CycleMessage));
            rejectedPaths.Add(path);
        }

        // The entries rejected so far are left out, so the graph has no cycle, and a cycle found below leaves the subject.
        foreach (var path in rejectedPaths)
        {
            graph.Remove(ToAbsolutePath(path, [], ownPath)!);
        }

        foreach (var path in FindLongChains(graph, computed, ownPath))
        {
            issues.Add(new VirtualPropertyIssue(path, VirtualIssueField.Value, $"The entry reads through more than {MaximumChainLength} other entries in a row."));
            rejectedPaths.Add(path);
            graph.Remove(ToAbsolutePath(path, [], ownPath)!);
        }

        if (ownPath is not null && otherSubjects is { Count: > 0 })
        {
            var otherGraph = OtherSubjectGraphs.GetValue(otherSubjects, CreateOtherSubjectGraph);
            foreach (var (path, chain) in FindCycles(graph, otherGraph, computed, ownPath))
            {
                issues.Add(new VirtualPropertyIssue(path, VirtualIssueField.Value, $"The entry reads itself through {string.Join(" -> ", chain)}."));
                rejectedPaths.Add(path);
            }
        }

        rejected = rejectedPaths.ToImmutable();
        return issues.ToImmutable();
    }

    /// <summary>Whether a name has letters, digits and underscores only and does not start with a digit.</summary>
    internal static bool IsIdentifier(string name) =>
        name.Length > 0 && (char.IsAsciiLetter(name[0]) || name[0] == '_') && name.All(character => char.IsAsciiLetterOrDigit(character) || character == '_');

    // Collects the issues of the entries and the valid expression, binding and integral entries by their path in the tree; an
    // attribute's path joins its property's path with '@', as the registry names attribute properties.
    private static void Walk(
        IReadOnlyDictionary<string, VirtualProperty>? entries,
        VirtualEntryPlace place,
        string? parentPath,
        string[] level,
        Findings findings)
    {
        if (entries is null)
        {
            return;
        }

        var separator = VirtualEntryChecks.IsAttribute(place) ? '@' : '/';
        foreach (var (name, property) in entries)
        {
            var path = parentPath is null ? name : parentPath + separator + name;
            if (!IsIdentifier(name))
            {
                findings.Issues.Add(new VirtualPropertyIssue(path, VirtualIssueField.Name, NameMessage));
                continue;
            }

            if (VirtualEntryChecks.Check(name, property, findings.Rules, place) is { } issue)
            {
                findings.Issues.Add(new VirtualPropertyIssue(path, issue.Field, issue.Message));
                findings.Rejected.Add(path);
                continue;
            }

            if (property.Properties is { } children)
            {
                Walk(children, VirtualEntryPlace.Nested, path, [.. level, name], findings);
                continue;
            }

            if (property.Items is { } items)
            {
                // The runtime creates the children with this path prefix; one level segment, so '..' leads to the subject
                // holding the dictionary.
                Walk(items, VirtualEntryPlace.Item, path + JsonDictionary.ItemPathSuffix, [.. level, name + JsonDictionary.ItemPathSuffix], findings);
                continue;
            }

            WalkValueEntry(property, place, path, level, findings);
        }
    }

    private static void WalkValueEntry(VirtualProperty property, VirtualEntryPlace place, string path, string[] level, Findings findings)
    {
        // An attribute is on the same subject as its property, so its relative paths start at the same level.
        findings.Computed[path] = new ComputedEntry(level, GetReadPaths(property));
        var attributePlace = place is VirtualEntryPlace.Item or VirtualEntryPlace.ItemAttribute
            ? VirtualEntryPlace.ItemAttribute
            : VirtualEntryPlace.Attribute;
        Walk(property.Attributes, attributePlace, path, level, findings);
    }

    private static string[] GetReadPaths(VirtualProperty property)
    {
        if (property.Path is { } path)
        {
            return [path];
        }

        // A JSON entry reads no other entry.
        return (property.Expression ?? property.Integral) is { } text && VirtualExpression.TryParse(text, out var expression, out _) ? [.. expression.Paths] : [];
    }

    private static void AddEntries(Dictionary<string, GraphEntry> graph, string? subjectPath, Dictionary<string, ComputedEntry> computed)
    {
        foreach (var (path, entry) in computed)
        {
            graph.TryAdd(ToAbsolutePath(path, [], subjectPath)!, new GraphEntry(subjectPath, entry));
        }
    }

    private static Dictionary<string, GraphEntry> CreateOtherSubjectGraph(IReadOnlyDictionary<string, VirtualEntries> otherSubjects)
    {
        var graph = new Dictionary<string, GraphEntry>(StringComparer.Ordinal);
        foreach (var (subjectPath, entries) in otherSubjects)
        {
            AddEntries(graph, subjectPath, Collect(entries));
        }

        return graph;
    }

    // The subject's own entries take precedence over those of other subjects at the same absolute path.
    private static bool TryGetEntry(
        Dictionary<string, GraphEntry> graph, Dictionary<string, GraphEntry>? otherGraph, string path, out GraphEntry entry) =>
        graph.TryGetValue(path, out entry) || (otherGraph is not null && otherGraph.TryGetValue(path, out entry));

    // Finds the entry an absolute read path leads to, and its path in the graph. An entry of a child of a dictionary leads
    // to the item entry, whose path has [*] in place of the key. A dictionary has no dictionary in its items, so one segment
    // at most stands for a child; the other segments with brackets belong to the path of a subject in a collection.
    private static bool TryFindEntry(
        Dictionary<string, GraphEntry> graph, Dictionary<string, GraphEntry>? otherGraph, string path, out string key, out GraphEntry entry)
    {
        key = path;
        if (TryGetEntry(graph, otherGraph, path, out entry))
        {
            return true;
        }

        if (!path.Contains(']'))
        {
            return false;
        }

        var segments = path.Split('/');
        for (var index = 0; index < segments.Length; index++)
        {
            var segment = segments[index];
            var bracket = segment.IndexOf('[');
            if (bracket > 0 && segment.EndsWith(']'))
            {
                segments[index] = segment[..bracket] + JsonDictionary.ItemPathSuffix;
                key = string.Join('/', segments);
                if (TryGetEntry(graph, otherGraph, key, out entry))
                {
                    return true;
                }

                segments[index] = segment;
            }
        }

        key = path;
        return false;
    }

    private static Dictionary<string, ComputedEntry> Collect(VirtualEntries entries)
    {
        var findings = new Findings(entries.Rules);
        Walk(entries.Properties, VirtualEntryPlace.Root, parentPath: null, level: [], findings);
        return findings.Computed;
    }

    // The entries of the subject that read themselves through the graph, with the entries in between.
    private static IEnumerable<(string Path, List<string> Chain)> FindCycles(
        Dictionary<string, GraphEntry> graph, Dictionary<string, GraphEntry>? otherGraph, Dictionary<string, ComputedEntry> computed, string? ownPath)
    {
        foreach (var path in computed.Keys)
        {
            var start = ToAbsolutePath(path, [], ownPath)!;
            if (TryGetEntry(graph, otherGraph, start, out var entry) && FindChain(graph, otherGraph, entry, start, []) is { } chain)
            {
                yield return (path, chain);
            }
        }
    }

    // The entries of the subject that read through more than MaximumChainLength entries of the subject in a row. Without
    // recursion, as the chains can be long; the graph has no cycle.
    private static List<string> FindLongChains(Dictionary<string, GraphEntry> graph, Dictionary<string, ComputedEntry> computed, string? ownPath)
    {
        var lengths = new Dictionary<string, int>(StringComparer.Ordinal);
        var pending = new Stack<string>();
        foreach (var start in graph.Keys)
        {
            pending.Push(start);
            while (pending.TryPeek(out var current))
            {
                if (lengths.ContainsKey(current) || TryMeasureChain(graph, lengths, pending, current))
                {
                    pending.Pop();
                }
            }
        }

        return [.. computed.Keys.Where(path => lengths.TryGetValue(ToAbsolutePath(path, [], ownPath)!, out var length) && length > MaximumChainLength)];
    }

    // Sets the length of the longest chain below current once those of the entries it reads are known, and otherwise
    // pushes the entries it reads that are not measured yet.
    private static bool TryMeasureChain(Dictionary<string, GraphEntry> graph, Dictionary<string, int> lengths, Stack<string> pending, string current)
    {
        var (subjectPath, entry) = graph[current];
        var length = 0;
        var isReady = true;
        foreach (var read in entry.ReadPaths)
        {
            if (ToAbsolutePath(read, entry.Level, subjectPath) is not { } path || !TryFindEntry(graph, otherGraph: null, path, out var next, out _))
            {
                continue;
            }

            if (lengths.TryGetValue(next, out var nextLength))
            {
                length = Math.Max(length, nextLength + 1);
            }
            else
            {
                pending.Push(next);
                isReady = false;
            }
        }

        if (isReady)
        {
            lengths[current] = length;
        }

        return isReady;
    }

    // The entries from current back to start, without start; null when there is no way back.
    private static List<string>? FindChain(
        Dictionary<string, GraphEntry> graph, Dictionary<string, GraphEntry>? otherGraph, GraphEntry current, string start, HashSet<string> visited)
    {
        var (subjectPath, entry) = current;
        foreach (var read in entry.ReadPaths)
        {
            if (ToAbsolutePath(read, entry.Level, subjectPath) is not { } path || !TryFindEntry(graph, otherGraph, path, out var next, out var nextEntry))
            {
                continue;
            }

            if (next == start)
            {
                return [];
            }

            if (visited.Add(next) && FindChain(graph, otherGraph, nextEntry, start, visited) is { } chain)
            {
                chain.Insert(0, path);
                return chain;
            }
        }

        return null;
    }

    // The absolute path that a read path of an entry on the given level of a subject leads to; null when it goes above
    // the root. A subject without a path sits at the root, and its absolute read paths lead nowhere, as it cannot be told
    // whether they lead into it.
    private static string? ToAbsolutePath(string path, string[] level, string? subjectPath)
    {
        var isAbsolute = path.StartsWith('/');
        if (isAbsolute && subjectPath is null)
        {
            return null;
        }

        List<string> segments = isAbsolute ? [] : [.. subjectPath?.Split('/', StringSplitOptions.RemoveEmptyEntries) ?? [], .. level];
        return AppendSegments(segments, path) ? "/" + string.Join('/', segments) : null;
    }

    // Applies the segments of a path to the given ones; false when it goes above the first of them. Repeated separators
    // lead where one does, as the runtime skips them.
    private static bool AppendSegments(List<string> segments, string path)
    {
        foreach (var segment in path.Split('/'))
        {
            if (segment is "" or ".")
            {
                continue;
            }

            if (segment == "..")
            {
                if (segments.Count == 0)
                {
                    return false;
                }

                segments.RemoveAt(segments.Count - 1);
            }
            else
            {
                segments.Add(segment);
            }
        }

        return true;
    }

    // What a walk over a tree collects, under the rules of the subject type of the tree.
    private sealed class Findings(VirtualEntryRules rules)
    {
        public VirtualEntryRules Rules { get; } = rules;

        public ImmutableArray<VirtualPropertyIssue>.Builder Issues { get; } = ImmutableArray.CreateBuilder<VirtualPropertyIssue>();

        public ImmutableHashSet<string>.Builder Rejected { get; } = ImmutableHashSet.CreateBuilder<string>(StringComparer.Ordinal);

        public Dictionary<string, ComputedEntry> Computed { get; } = new(StringComparer.Ordinal);
    }

    // An expression, binding or integral entry: the level of the subject it is on, as path segments, and the paths it reads.
    private sealed record ComputedEntry(string[] Level, string[] ReadPaths);

    // An entry in the graph of absolute paths: the canonical path of its subject and the entry.
    private readonly record struct GraphEntry(string? SubjectPath, ComputedEntry Entry);
}
