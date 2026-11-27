using System.Collections.Immutable;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Paths;

namespace HomeBlaze.Authorization.Internal;

/// <summary>
/// Checks path patterns: whether one is valid, whether those of a role start with the separator as the application
/// writes them, whether one or those of a role name subjects instead of members, and whether a deny pattern leaves
/// what is below the member it names allowed.
/// </summary>
internal static class PathPatternChecks
{
    private static readonly HomeBlazeMemberTagProvider TagProvider = new();

    // The name of the role a pattern is validated in, removed from the error since the pattern belongs to no role.
    private const string PatternValidationRoleName = "PatternValidation";

    /// <summary>
    /// Gets why a path pattern is invalid, or null when it is valid: the application refuses it, see
    /// <see cref="FindLeadingSeparatorError(AuthorizationRole, char)"/>, or it does not compile in a role with one rule holding it, as the
    /// library parses patterns only while compiling.
    /// </summary>
    public static string? Validate(string pattern, PathProviderBase pathProvider)
    {
        if (GetLeadingSeparatorError(pattern, roleName: null, pathProvider.PathSeparator) is { } error)
        {
            return error;
        }

        var role = new AuthorizationRole
        {
            Name = PatternValidationRoleName,
            Allow = [new PermissionRule { Paths = [pattern], Actions = [PermissionAction.Read] }]
        };

        try
        {
            AuthorizationDefinition.Create([role], [], [], pathProvider, TagProvider).Compile([PatternValidationRoleName]);
            return null;
        }
        catch (AuthorizationException exception)
        {
            return exception.Message.Replace($" of role '{PatternValidationRoleName}'", "", StringComparison.Ordinal);
        }
    }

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

        return string.Join(' ', entryPatterns.Select(pattern => FormatWarning(pattern, pathProvider.PathSeparator)));
    }

    /// <summary>
    /// Gets the warning of one valid path pattern without a wildcard that names an entry below one of
    /// <paramref name="roots"/>, as
    /// <see cref="GetWarning(AuthorizationRole, IReadOnlyDictionary{IInterceptorSubject, RegisteredSubject}, PathProviderBase, ref List{RegisteredSubject}?)"/>
    /// gives it for a role, or null.
    /// </summary>
    public static string? GetWarning(string pattern, List<RegisteredSubject> roots, PathProviderBase pathProvider)
    {
        // Left out when resolving fails, as for a role.
        try
        {
            return NamesEntry(pattern, roots, pathProvider) ? FormatWarning(pattern, pathProvider.PathSeparator) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Gets the warning of one valid deny path pattern without a wildcard that names, below one of <paramref name="roots"/>,
    /// a property that can hold subjects rather than an entry of it: the pattern matches that property alone, so the
    /// members of the subjects it holds keep their access when reached by their own paths. Null otherwise, also when
    /// resolving the pattern fails.
    /// </summary>
    public static string? GetDenyWarning(string pattern, List<RegisteredSubject> roots, PathProviderBase pathProvider)
    {
        try
        {
            foreach (var root in roots)
            {
                if (pathProvider.TryGetPropertyFromPath(root, pattern) is { Index: null, Property.CanContainSubjects: true })
                {
                    var separator = pathProvider.PathSeparator;
                    return $"Path pattern '{pattern}' matches only that member, not what is below it: the members of the subjects it holds keep their access when reached by their own paths. Use '{pattern}{separator}**' to deny everything below it as well.";
                }
            }

            return null;
        }
        catch (Exception)
        {
            // As for the warning of an entry: the graph can change while it is read and the getters on the path can throw.
            return null;
        }
    }

    /// <summary>
    /// Gets the attached subjects without parents among <paramref name="knownSubjects"/>, which patterns are resolved below.
    /// </summary>
    // Parents before IsAttached, see RegisteredSubject.IsAttached.
    public static List<RegisteredSubject> GetRoots(IReadOnlyDictionary<IInterceptorSubject, RegisteredSubject> knownSubjects) =>
        knownSubjects.Values.Where(static subject => subject.Parents.Length == 0 && subject.IsAttached).ToList();

    private static string FormatWarning(string pattern, char separator) =>
        $"Path pattern '{pattern}' names a subject, not a member, and matches nothing; use '{pattern}{separator}**' for the subject and everything below it, or '{pattern}{separator}*' for its members.";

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
