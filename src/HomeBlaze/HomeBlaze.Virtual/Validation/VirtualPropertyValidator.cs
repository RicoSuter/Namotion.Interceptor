using System.Collections.Immutable;
using HomeBlaze.Virtual.Model;
using HomeBlaze.Virtual.Runtime;

namespace HomeBlaze.Virtual.Validation;

/// <summary>Checks the properties of a virtual subject; the editor and the runtime use the same rules.</summary>
public static class VirtualPropertyValidator
{
    private const string CycleMessage = "The entry reads itself through other entries.";
    private const string NameMessage = "A name has letters, digits and underscores only and does not start with a digit.";

    /// <summary>
    /// Gets the issues of a tree: each invalid entry, without the entries below it, and each entry that reads itself
    /// through other entries of the same subject or, with <paramref name="ownPath"/> and
    /// <paramref name="otherSubjects"/>, through entries of other virtual subjects.
    /// </summary>
    /// <param name="properties">The entries of the virtual subject.</param>
    /// <param name="ownPath">The canonical path of the virtual subject, to follow absolute paths into it; null when it has none.</param>
    /// <param name="otherSubjects">The entries of the other virtual subjects by their canonical paths; see <see cref="VirtualSubject.GetOtherVirtualSubjects"/>.</param>
    public static ImmutableArray<VirtualPropertyIssue> Validate(
        IReadOnlyDictionary<string, VirtualProperty>? properties,
        string? ownPath = null,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, VirtualProperty>?>? otherSubjects = null) =>
        Validate(properties, ownPath, otherSubjects, out _);

    /// <summary>
    /// Gets the issues of a tree and the paths of the entries to skip. An entry whose name is no identifier is not among
    /// them, as its path can equal the path of a valid entry, such as <c>Pv/Good</c>; it is skipped by its name instead.
    /// </summary>
    internal static ImmutableArray<VirtualPropertyIssue> Validate(
        IReadOnlyDictionary<string, VirtualProperty>? properties, string? ownPath,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, VirtualProperty>?>? otherSubjects, out ImmutableHashSet<string> rejected)
    {
        var issues = ImmutableArray.CreateBuilder<VirtualPropertyIssue>();
        var rejectedPaths = ImmutableHashSet.CreateBuilder<string>(StringComparer.Ordinal);
        var computed = new Dictionary<string, ComputedEntry>(StringComparer.Ordinal);
        Walk(properties, VirtualEntryPlace.Root, parentPath: null, level: [], issues, rejectedPaths, computed);
        var graph = new Dictionary<string, (string? SubjectPath, ComputedEntry Entry)>(StringComparer.Ordinal);
        AddEntries(graph, ownPath, computed);
        foreach (var (path, _) in FindCycles(graph, computed, ownPath))
        {
            issues.Add(new VirtualPropertyIssue(path, CycleMessage));
            rejectedPaths.Add(path);
        }

        if (ownPath is not null && otherSubjects is { Count: > 0 })
        {
            // The entries rejected so far are not added, so a cycle found now leaves the subject.
            foreach (var path in rejectedPaths)
            {
                graph.Remove(ToAbsolutePath(path, [], ownPath)!);
            }

            foreach (var (subjectPath, entries) in otherSubjects)
            {
                AddEntries(graph, subjectPath, Collect(entries));
            }

            foreach (var (path, chain) in FindCycles(graph, computed, ownPath))
            {
                issues.Add(new VirtualPropertyIssue(path, $"The entry reads itself through {string.Join(" -> ", chain)}."));
                rejectedPaths.Add(path);
            }
        }

        rejected = rejectedPaths.ToImmutable();
        return issues.ToImmutable();
    }

    /// <summary>Whether a name has letters, digits and underscores only and does not start with a digit.</summary>
    internal static bool IsIdentifier(string name) =>
        name.Length > 0 && (char.IsAsciiLetter(name[0]) || name[0] == '_') && name.All(character => char.IsAsciiLetterOrDigit(character) || character == '_');

    /// <summary>
    /// Checks one entry with a valid name, not the entries below it; null when it is valid, otherwise the message of the
    /// issue.
    /// </summary>
    private static string? Check(string name, VirtualProperty property, VirtualEntryPlace place)
    {
        // The generated properties of a subject type list every property it declares, so a new one is reserved too.
        if (place == VirtualEntryPlace.Root && VirtualSubject.DefaultProperties.ContainsKey(name))
        {
            return $"The name {name} is taken by a property of the virtual subject.";
        }

        if (place == VirtualEntryPlace.Nested && VirtualNode.DefaultProperties.ContainsKey(name))
        {
            return $"The name {name} is taken by a property of the nested subject.";
        }

        var sourceCount = (property.Expression is null ? 0 : 1) + (property.Path is null ? 0 : 1) + (property.Properties is null ? 0 : 1);
        if (sourceCount != 1)
        {
            return "An entry has exactly one of expression, path or properties.";
        }

        return property.Properties is null ? CheckValueEntry(property) : CheckNestedEntry(property, place);
    }

    private static string? CheckNestedEntry(VirtualProperty property, VirtualEntryPlace place)
    {
        if (place == VirtualEntryPlace.Attribute)
        {
            return "An attribute cannot hold properties.";
        }

        return property.DataType is null && property.State is null && property.Attributes is null
            ? null
            : "A nested subject has no data type, state or attributes.";
    }

    private static string? CheckValueEntry(VirtualProperty property)
    {
        if (property.DataType is not { } dataType)
        {
            return "A data type is required.";
        }

        if (!Enum.IsDefined(dataType))
        {
            return "The data type is not known.";
        }

        if (property.Path is { } path && string.IsNullOrWhiteSpace(path))
        {
            return "A path is required.";
        }

        if (property.Expression is not { } text)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            return "An expression is required.";
        }

        return VirtualExpression.TryParse(text, out _, out var error) ? null : error;
    }

    // Collects the issues of the entries and the valid expression and binding entries by their path in the tree; an
    // attribute's path joins its property's path with '@', as the registry names attribute properties.
    private static void Walk(
        IReadOnlyDictionary<string, VirtualProperty>? entries,
        VirtualEntryPlace place,
        string? parentPath,
        string[] level,
        ImmutableArray<VirtualPropertyIssue>.Builder issues,
        ImmutableHashSet<string>.Builder rejected,
        Dictionary<string, ComputedEntry> computed)
    {
        if (entries is null)
        {
            return;
        }

        var separator = place == VirtualEntryPlace.Attribute ? '@' : '/';
        foreach (var (name, property) in entries)
        {
            var path = parentPath is null ? name : parentPath + separator + name;
            if (!IsIdentifier(name))
            {
                issues.Add(new VirtualPropertyIssue(path, NameMessage));
                continue;
            }

            if (Check(name, property, place) is { } message)
            {
                issues.Add(new VirtualPropertyIssue(path, message));
                rejected.Add(path);
                continue;
            }

            if (property.Properties is { } children)
            {
                Walk(children, VirtualEntryPlace.Nested, path, [.. level, name], issues, rejected, computed);
                continue;
            }

            // An attribute is on the same subject as its property, so its relative paths start at the same level.
            computed[path] = new ComputedEntry(level, GetReadPaths(property));
            Walk(property.Attributes, VirtualEntryPlace.Attribute, path, level, issues, rejected, computed);
        }
    }

    private static string[] GetReadPaths(VirtualProperty property)
    {
        if (property.Path is { } path)
        {
            return [path];
        }

        return property.Expression is { } text && VirtualExpression.TryParse(text, out var expression, out _) ? [.. expression.Paths] : [];
    }

    private static void AddEntries(
        Dictionary<string, (string? SubjectPath, ComputedEntry Entry)> graph, string? subjectPath, Dictionary<string, ComputedEntry> computed)
    {
        foreach (var (path, entry) in computed)
        {
            graph.TryAdd(ToAbsolutePath(path, [], subjectPath)!, (subjectPath, entry));
        }
    }

    private static Dictionary<string, ComputedEntry> Collect(IReadOnlyDictionary<string, VirtualProperty>? properties)
    {
        var computed = new Dictionary<string, ComputedEntry>(StringComparer.Ordinal);
        Walk(properties, VirtualEntryPlace.Root, parentPath: null, level: [], ImmutableArray.CreateBuilder<VirtualPropertyIssue>(), ImmutableHashSet.CreateBuilder<string>(), computed);
        return computed;
    }

    // The entries of the subject that read themselves through the graph, with the entries in between.
    private static IEnumerable<(string Path, List<string> Chain)> FindCycles(
        Dictionary<string, (string? SubjectPath, ComputedEntry Entry)> graph, Dictionary<string, ComputedEntry> computed, string? ownPath)
    {
        foreach (var path in computed.Keys)
        {
            var start = ToAbsolutePath(path, [], ownPath)!;
            if (graph.ContainsKey(start) && FindChain(graph, start, start, []) is { } chain)
            {
                yield return (path, chain);
            }
        }
    }

    // The entries from current back to start, without start; null when there is no way back.
    private static List<string>? FindChain(
        Dictionary<string, (string? SubjectPath, ComputedEntry Entry)> graph, string current, string start, HashSet<string> visited)
    {
        var (subjectPath, entry) = graph[current];
        foreach (var read in entry.ReadPaths)
        {
            var next = ToAbsolutePath(read, entry.Level, subjectPath);
            if (next == start)
            {
                return [];
            }

            if (next is not null && graph.ContainsKey(next) && visited.Add(next) && FindChain(graph, next, start, visited) is { } chain)
            {
                chain.Insert(0, next);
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

    // An expression or binding entry: the level of the subject it is on, as path segments, and the paths it reads.
    private sealed record ComputedEntry(string[] Level, string[] ReadPaths);
}
