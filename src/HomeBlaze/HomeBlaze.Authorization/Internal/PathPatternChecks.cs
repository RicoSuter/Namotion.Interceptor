using System.Collections.Concurrent;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Paths;

namespace HomeBlaze.Authorization.Internal;

/// <summary>
/// Checks path patterns: whether one is valid, whether one or those of a role name subjects instead of members, and
/// whether a deny pattern leaves what is below the member it names allowed, against the graph of the current root, and
/// whether a deny rule matches any member of a known subject. Also checks whether a type name is valid. Validation results are cached per value. Thread-safe.
/// </summary>
internal sealed class PathPatternChecks
{
    private const int MaxCachedValues = 1024;

    // The name of the role a selector is validated in, removed from the error since the selector belongs to no role.
    private const string ValidationRoleName = "SelectorValidation";

    private static readonly HomeBlazeMemberTagProvider TagProvider = new();

    private readonly ISubjectRegistry _registry;
    private readonly Func<IInterceptorSubject?> _rootProvider;
    private readonly PathProviderBase _pathProvider;

    // The result depends only on the value and the path provider; cleared when full, as an editor validates per keystroke.
    private readonly ConcurrentDictionary<string, string?> _pathPatternErrors = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string?> _typeNameErrors = new(StringComparer.Ordinal);

    public PathPatternChecks(ISubjectRegistry registry, Func<IInterceptorSubject?> rootProvider, PathProviderBase pathProvider)
    {
        _registry = registry;
        _rootProvider = rootProvider;
        _pathProvider = pathProvider;
    }

    /// <summary>
    /// Gets why a path pattern is invalid, or null when it is valid: it does not compile in a role with one rule holding
    /// it, as the library parses patterns only while compiling.
    /// </summary>
    public string? Validate(string pattern) =>
        GetCachedError(_pathPatternErrors, pattern, static (pattern, pathProvider) =>
            GetCompileError(new PermissionRule { Paths = [pattern], Actions = [PermissionAction.Read] }, pathProvider));

    /// <summary>
    /// Gets why a type name of a rule is invalid, or null when it is valid: it does not compile in a role with one rule
    /// holding it.
    /// </summary>
    public string? ValidateTypeName(string typeName) =>
        GetCachedError(_typeNameErrors, typeName, static (typeName, pathProvider) =>
            GetCompileError(new PermissionRule { Types = [typeName], Actions = [PermissionAction.Read] }, pathProvider));

    /// <summary>
    /// Gets the warning of one path pattern that names an entry, as <see cref="GetWarning(AuthorizationRole, RegisteredSubject, PathProviderBase)"/>
    /// gives it for a role, or null, also when it has a wildcard, is invalid, or the root of the graph is not loaded.
    /// </summary>
    public string? GetWarning(string pattern) => GetValidPatternWarning(pattern, GetEntryWarning);

    /// <summary>
    /// Gets the warning of one deny path pattern that names a property that can hold subjects rather than an entry of
    /// it: the pattern matches that property alone, so the members of the subjects it holds keep their access when
    /// reached by their own paths. Null otherwise, also when it has a wildcard, is invalid, or the root of the graph is
    /// not loaded.
    /// </summary>
    public string? GetDenyWarning(string pattern) => GetValidPatternWarning(pattern, GetPropertyWarning);

    /// <summary>
    /// Gets the warnings of the path patterns of <paramref name="role"/>, see
    /// <see cref="GetWarning(AuthorizationRole, RegisteredSubject, PathProviderBase)"/>, or null when the root of the
    /// graph is not loaded.
    /// </summary>
    public string? GetWarnings(AuthorizationRole role) =>
        _rootProvider()?.TryGetRegisteredSubject() is { } root ? GetWarning(role, root, _pathProvider) : null;

    /// <summary>
    /// Gets whether a deny rule matches a member of a known subject, see <see cref="DenyRuleMatcher.Matches"/>, or null
    /// when it does not compile or the root of the graph is not loaded.
    /// </summary>
    public bool? DenyRuleMatchesAnyMember(PermissionRule rule) =>
        _rootProvider() is { } root ? ScanForMatch(rule, root) : null;

    private string? GetCachedError(ConcurrentDictionary<string, string?> errors, string value, Func<string, PathProviderBase, string?> validate)
    {
        if (errors.TryGetValue(value, out var error))
        {
            return error;
        }

        error = validate(value, _pathProvider);
        if (errors.Count >= MaxCachedValues)
        {
            errors.Clear();
        }

        return errors.GetOrAdd(value, error);
    }

    // The graph can change while it is read and the getters on the paths of the rule can throw; the answer is advisory,
    // so it is then taken as a match, which warns of nothing.
    private bool? ScanForMatch(PermissionRule rule, IInterceptorSubject root)
    {
        if (DenyRuleMatcher.Create(rule, _pathProvider, root) is not { } matcher)
        {
            return null;
        }

        try
        {
            return matcher.MatchesAny(_registry.KnownSubjects.Values);
        }
        catch (Exception)
        {
            return true;
        }
    }

    private string? GetValidPatternWarning(string pattern, Func<string, RegisteredSubject, PathProviderBase, string?> getWarning) =>
        !pattern.Contains('*') && Validate(pattern) is null && _rootProvider()?.TryGetRegisteredSubject() is { } root
            ? TryCheck(root, (pattern, root, pathProvider: _pathProvider, getWarning), static state => state.getWarning(state.pattern, state.root, state.pathProvider))
            : null;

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

    // The graph can change while it is read, and resolving a pattern calls the getters on its path, which can throw. The
    // warning is advisory, so it is then left out rather than failing the policy.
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

    private static string? GetPropertyWarning(string pattern, RegisteredSubject root, PathProviderBase pathProvider)
    {
        if (pathProvider.TryGetPropertyFromPath(root, pattern) is { Index: null, Property.CanContainSubjects: true })
        {
            var separator = pathProvider.PathSeparator;
            return $"Path pattern '{pattern}' matches only that member, not what is below it: the members of the subjects it holds keep their access when reached by their own paths. Use '{pattern}{separator}**' to deny everything below it as well.";
        }

        return null;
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
