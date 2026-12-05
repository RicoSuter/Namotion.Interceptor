using System.Collections.Immutable;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Paths;

namespace HomeBlaze.Authorization.Internal;

/// <summary>
/// Checks whether the path patterns of a role name subjects instead of members.
/// </summary>
internal static class PathPatternChecks
{
    // A pattern without a wildcard that resolves to an entry of a dictionary or collection, such as a device in a folder,
    // names a subject that has no member of its own and matches nothing, which the policy cannot tell without the graph.
    // The graph can change while it is read, as in AuthorizationService.BuildSnapshot, and resolving a pattern calls the
    // getters on its path, which can throw. The warning is advisory, so it is then left out rather than failing the policy.
    public static string? GetWarning(AuthorizationRole role, RegisteredSubject root, PathProviderBase pathProvider)
    {
        // Paths start at the root only while it has no parents, see AuthorizationDefinition.Create.
        if (root.Parents.Length > 0)
        {
            return null;
        }

        List<string>? entryPatterns = null;
        try
        {
            AddEntryPatterns(role.Allow, root, pathProvider, ref entryPatterns);
            AddEntryPatterns(role.Deny, root, pathProvider, ref entryPatterns);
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
        RegisteredSubject root,
        PathProviderBase pathProvider,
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

                if (NamesEntry(pattern, root, pathProvider))
                {
                    (entryPatterns ??= []).Add(pattern);
                }
            }
        }
    }

    // A pattern names an entry when it resolves to an entry holding a subject rather than to a member.
    private static bool NamesEntry(string pattern, RegisteredSubject root, PathProviderBase pathProvider) =>
        pathProvider.TryGetPropertyFromPath(root, pattern) is { Index: not null } &&
        pathProvider.TryGetSubjectFromPath(root, pattern) is not null;
}
