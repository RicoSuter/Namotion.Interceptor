using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Paths;

namespace HomeBlaze.Authorization.Internal;

/// <summary>
/// Checks path patterns: whether one is valid, whether one or those of a role name subjects instead of members, and
/// whether a deny pattern leaves what is below the member it names allowed. Also checks whether a type name is valid.
/// </summary>
internal static class PathPatternChecks
{
    private static readonly HomeBlazeMemberTagProvider TagProvider = new();

    // The name of the role a selector is validated in, removed from the error since the selector belongs to no role.
    private const string ValidationRoleName = "SelectorValidation";

    /// <summary>
    /// Gets why a path pattern is invalid, or null when it is valid: it does not compile in a role with one rule holding
    /// it, as the library parses patterns only while compiling.
    /// </summary>
    public static string? Validate(string pattern, PathProviderBase pathProvider) =>
        GetCompileError(new PermissionRule { Paths = [pattern], Actions = [PermissionAction.Read] }, pathProvider);

    /// <summary>
    /// Gets why a type name of a rule is invalid, or null when it is valid: it does not compile in a role with one rule
    /// holding it.
    /// </summary>
    public static string? ValidateTypeName(string typeName, PathProviderBase pathProvider) =>
        GetCompileError(new PermissionRule { Types = [typeName], Actions = [PermissionAction.Read] }, pathProvider);

    private static string? GetCompileError(PermissionRule rule, PathProviderBase pathProvider)
    {
        var role = new AuthorizationRole { Name = ValidationRoleName, Allow = [rule] };

        try
        {
            AuthorizationDefinition.Create([role], [], [], pathProvider, RoleCompiler.ValidationRoot, TagProvider).Compile([ValidationRoleName]);
            return null;
        }
        catch (AuthorizationException exception)
        {
            return exception.Message.Replace($" of role '{ValidationRoleName}'", "", StringComparison.Ordinal);
        }
    }

    // A pattern without a wildcard that resolves to an entry of a dictionary or collection, such as a device in a folder,
    // names a subject that has no member of its own and matches nothing, which the policy cannot tell without the graph.
    public static string? GetWarning(AuthorizationRole role, RegisteredSubject root, PathProviderBase pathProvider)
    {
        return TryCheck(root, (role, root, pathProvider), static state => JoinWarnings(state.role, state.root, state.pathProvider));
    }

    /// <summary>
    /// Gets the warning of one valid path pattern without a wildcard that names an entry below <paramref name="root"/>, as
    /// <see cref="GetWarning(AuthorizationRole, RegisteredSubject, PathProviderBase)"/> gives it for a role, or null.
    /// </summary>
    public static string? GetWarning(string pattern, RegisteredSubject root, PathProviderBase pathProvider)
    {
        return TryCheck(root, (pattern, root, pathProvider), static state => GetEntryWarning(state.pattern, state.root, state.pathProvider));
    }

    /// <summary>
    /// Gets the warning of one valid deny path pattern without a wildcard that names, below <paramref name="root"/>, a
    /// property that can hold subjects rather than an entry of it: the pattern matches that property alone, so the
    /// members of the subjects it holds keep their access when reached by their own paths. Null otherwise, also when
    /// resolving the pattern fails or the root has parents.
    /// </summary>
    public static string? GetDenyWarning(string pattern, RegisteredSubject root, PathProviderBase pathProvider)
    {
        return TryCheck(root, (pattern, root, pathProvider), static state =>
        {
            if (state.pathProvider.TryGetPropertyFromPath(state.root, state.pattern) is { Index: null, Property.CanContainSubjects: true })
            {
                var separator = state.pathProvider.PathSeparator;
                return $"Path pattern '{state.pattern}' matches only that member, not what is below it: the members of the subjects it holds keep their access when reached by their own paths. Use '{state.pattern}{separator}**' to deny everything below it as well.";
            }

            return null;
        });
    }

    // The graph can change while it is read, as in AuthorizationService.BuildSnapshot, and resolving a pattern calls the
    // getters on its path, which can throw. The warning is advisory, so it is then left out rather than failing the policy.
    // Paths start at the root only while it has no parents, see AuthorizationDefinition.Create, so no pattern is resolved
    // below a root with parents.
    private static string? TryCheck<TState>(RegisteredSubject root, TState state, Func<TState, string?> check)
    {
        if (root.Parents.Length > 0)
        {
            return null;
        }

        try
        {
            return check(state);
        }
        catch (Exception)
        {
            return null;
        }
    }

    // Joins the entry warnings of the path patterns of role without a wildcard, each once, allow rules first; null without any.
    private static string? JoinWarnings(AuthorizationRole role, RegisteredSubject root, PathProviderBase pathProvider)
    {
        List<string>? warnings = null;
        foreach (var rule in role.Allow.Concat(role.Deny))
        {
            foreach (var pattern in rule.Paths)
            {
                if (!pattern.Contains('*') &&
                    GetEntryWarning(pattern, root, pathProvider) is { } warning &&
                    warnings?.Contains(warning) != true)
                {
                    (warnings ??= []).Add(warning);
                }
            }
        }

        return warnings is null ? null : string.Join(' ', warnings);
    }

    private static string? GetEntryWarning(string pattern, RegisteredSubject root, PathProviderBase pathProvider)
    {
        var separator = pathProvider.PathSeparator;
        return NamesEntry(pattern, root, pathProvider)
            ? $"Path pattern '{pattern}' names a subject, not a member, and matches nothing; use '{pattern}{separator}**' for the subject and everything below it, or '{pattern}{separator}*' for its members."
            : null;
    }

    // A pattern names an entry when it resolves to an entry holding a subject rather than to a member.
    private static bool NamesEntry(string pattern, RegisteredSubject root, PathProviderBase pathProvider) =>
        pathProvider.TryGetPropertyFromPath(root, pattern) is { Index: not null } &&
        pathProvider.TryGetSubjectFromPath(root, pattern) is not null;
}
