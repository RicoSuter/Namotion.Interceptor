using System.Collections.Immutable;
using Namotion.Interceptor.Authorization;

namespace HomeBlaze.Authorization.Internal;

/// <summary>
/// Checks the rules of roles for what the policy accepts but the application refuses: a path pattern without the
/// leading separator, see <see cref="PathPatternChecks"/>, and a tag that <see cref="HomeBlazeMemberTagProvider"/>
/// never gives, which would make a deny silently apply to nothing.
/// </summary>
internal static class RuleChecks
{
    /// <summary>Gets the error of each of <paramref name="roles"/> with a refused rule, by role name ignoring case, or null when there is none.</summary>
    public static Dictionary<string, string>? GetErrors(ImmutableArray<AuthorizationRole> roles, char separator)
    {
        Dictionary<string, string>? errors = null;
        foreach (var role in roles)
        {
            if ((PathPatternChecks.FindLeadingSeparatorError(role, separator) ??
                 FindUnknownTagError(role.Allow, role.Name) ??
                 FindUnknownTagError(role.Deny, role.Name)) is { } error)
            {
                (errors ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase))[role.Name] = error;
            }
        }

        return errors;
    }

    /// <summary>
    /// Gets the error in <paramref name="errors"/> of the first role among <paramref name="roleNames"/> and the roles
    /// they include, or null. Called before the policy compiles, so a name that is empty or names no role is skipped
    /// for the policy to report.
    /// </summary>
    public static string? FindError(string[] roleNames, ImmutableArray<AuthorizationRole> roles, Dictionary<string, string> errors)
    {
        var pending = new Stack<string>(roleNames);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (pending.TryPop(out var name))
        {
            if (string.IsNullOrEmpty(name) || !visited.Add(name))
            {
                continue;
            }

            if (errors.TryGetValue(name, out var error))
            {
                return error;
            }

            foreach (var include in GetIncludes(roles, name))
            {
                pending.Push(include);
            }
        }

        return null;
    }

    // An empty tag is left to the policy, which reports it.
    private static string? FindUnknownTagError(ImmutableArray<PermissionRule> rules, string roleName)
    {
        foreach (var rule in rules)
        {
            if (rule is null || rule.Tags.IsDefault)
            {
                continue;
            }

            foreach (var tag in rule.Tags)
            {
                if (!string.IsNullOrWhiteSpace(tag) && !HomeBlazeMemberTagProvider.IsKnownTag(tag))
                {
                    return $"Tag '{tag}' of role '{roleName}' is unknown; the tags are {HomeBlazeMemberTagProvider.KnownTagList}.";
                }
            }
        }

        return null;
    }

    private static ImmutableArray<string> GetIncludes(ImmutableArray<AuthorizationRole> roles, string name)
    {
        foreach (var role in roles)
        {
            if (string.Equals(role.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return role.Includes.IsDefault ? [] : role.Includes;
            }
        }

        return [];
    }
}
