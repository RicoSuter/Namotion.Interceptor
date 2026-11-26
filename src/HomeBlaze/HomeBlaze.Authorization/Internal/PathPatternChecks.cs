using System.Collections.Immutable;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Paths;

namespace HomeBlaze.Authorization.Internal;

/// <summary>
/// Checks path patterns: whether those of a role start with the separator as the application writes them, and whether
/// they name subjects instead of members.
/// </summary>
internal static class PathPatternChecks
{
    /// <summary>
    /// Gets the error of the first path pattern of <paramref name="role"/> that does not start with
    /// <paramref name="separator"/> or is the separator alone, or null when there is none.
    /// </summary>
    /// <remarks>
    /// The policy also takes a pattern without a leading separator, and its hint for the separator alone names
    /// <c>**</c>; every path the application shows starts with the separator, so its rules keep that one spelling.
    /// </remarks>
    public static string? FindLeadingSeparatorError(AuthorizationRole role, char separator) =>
        FindLeadingSeparatorError(role.Allow, role.Name, separator) ??
        FindLeadingSeparatorError(role.Deny, role.Name, separator);

    // A pattern without a wildcard that resolves to an entry of a dictionary or collection, such as a device in a folder,
    // names a subject that has no member of its own and matches nothing, which the policy cannot tell without the graph.
    // The graph can change while it is read, as in AuthorizationService.BuildSnapshot, and resolving a pattern calls the
    // getters on its path, which can throw. The warning is advisory, so it is then left out rather than failing the policy.
    public static string? GetWarning(
        AuthorizationRole role,
        IReadOnlyDictionary<IInterceptorSubject, RegisteredSubject> knownSubjects,
        PathProviderBase pathProvider,
        ref List<RegisteredSubject>? roots)
    {
        List<string>? entryPatterns = null;
        try
        {
            AddEntryPatterns(role.Allow, knownSubjects, pathProvider, ref roots, ref entryPatterns);
            AddEntryPatterns(role.Deny, knownSubjects, pathProvider, ref roots, ref entryPatterns);
        }
        catch (Exception)
        {
            return null;
        }

        if (entryPatterns is null)
        {
            return null;
        }

        var separator = pathProvider.PathSeparator;
        return string.Join(' ', entryPatterns.Select(pattern =>
            $"Path pattern '{pattern}' names a subject, not a member, and matches nothing; use '{pattern}{separator}**' for the subject and everything below it, or '{pattern}{separator}*' for its members."));
    }

    private static void AddEntryPatterns(
        ImmutableArray<PermissionRule> rules,
        IReadOnlyDictionary<IInterceptorSubject, RegisteredSubject> knownSubjects,
        PathProviderBase pathProvider,
        ref List<RegisteredSubject>? roots,
        ref List<string>? entryPatterns)
    {
        foreach (var rule in rules)
        {
            if (rule.Paths.IsDefault)
            {
                continue;
            }

            foreach (var pattern in rule.Paths)
            {
                if (pattern.Contains('*') || entryPatterns?.Contains(pattern) == true)
                {
                    continue;
                }

                roots ??= GetRoots(knownSubjects);
                if (NamesEntry(pattern, roots, pathProvider))
                {
                    (entryPatterns ??= []).Add(pattern);
                }
            }
        }
    }

    // Parents before IsAttached, see RegisteredSubject.IsAttached.
    private static List<RegisteredSubject> GetRoots(IReadOnlyDictionary<IInterceptorSubject, RegisteredSubject> knownSubjects) =>
        knownSubjects.Values.Where(static subject => subject.Parents.Length == 0 && subject.IsAttached).ToList();

    // A pattern matches the member paths below every root, so it names an entry when it resolves to an entry holding a
    // subject below one root and to a member below none.
    private static bool NamesEntry(string pattern, List<RegisteredSubject> roots, PathProviderBase pathProvider)
    {
        var namesEntry = false;
        foreach (var root in roots)
        {
            if (pathProvider.TryGetPropertyFromPath(root, pattern) is not { } resolved)
            {
                continue;
            }

            if (resolved.Index is null)
            {
                return false;
            }

            namesEntry |= pathProvider.TryGetSubjectFromPath(root, pattern) is not null;
        }

        return namesEntry;
    }

    private static string? FindLeadingSeparatorError(ImmutableArray<PermissionRule> rules, string roleName, char separator)
    {
        foreach (var rule in rules)
        {
            if (rule is null || rule.Paths.IsDefault)
            {
                continue;
            }

            foreach (var pattern in rule.Paths)
            {
                if (pattern is not null && GetLeadingSeparatorError(pattern, roleName, separator) is { } error)
                {
                    return error;
                }
            }
        }

        return null;
    }

    // An empty pattern is left to the policy, which reports it.
    private static string? GetLeadingSeparatorError(string pattern, string? roleName, char separator)
    {
        var ofRole = roleName is null ? string.Empty : $" of role '{roleName}'";
        if (pattern.Length > 0 && pattern[0] != separator)
        {
            return $"Path pattern '{pattern}'{ofRole} must start with '{separator}'.";
        }

        return pattern.Length == 1
            ? $"Path pattern '{pattern}'{ofRole} matches no member; use '{separator}**' for every member, or '{separator}*' for the members of the root."
            : null;
    }
}
