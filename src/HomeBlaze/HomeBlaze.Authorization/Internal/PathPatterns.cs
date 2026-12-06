using System.Collections.Concurrent;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Paths;

namespace HomeBlaze.Authorization.Internal;

/// <summary>
/// Validates path patterns and type names (cached per value) and computes the warnings of path patterns against the
/// current graph. Thread-safe.
/// </summary>
internal sealed class PathPatterns
{
    private const int MaxCachedValues = 1024;

    private readonly ISubjectRegistry _registry;
    private readonly Func<IInterceptorSubject?> _rootProvider;
    private readonly PathProviderBase _pathProvider;

    // The result depends only on the value and the path provider; cleared when full, as an editor validates per keystroke.
    private readonly ConcurrentDictionary<string, string?> _pathPatternErrors = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string?> _typeNameErrors = new(StringComparer.Ordinal);

    public PathPatterns(ISubjectRegistry registry, Func<IInterceptorSubject?> rootProvider, PathProviderBase pathProvider)
    {
        _registry = registry;
        _rootProvider = rootProvider;
        _pathProvider = pathProvider;
    }

    /// <summary>Gets why a path pattern is invalid, see <see cref="PathPatternChecks.Validate"/>, or null.</summary>
    public string? Validate(string pattern) => GetError(_pathPatternErrors, pattern, PathPatternChecks.Validate);

    /// <summary>Gets why a type name is invalid, see <see cref="PathPatternChecks.ValidateTypeName"/>, or null.</summary>
    public string? ValidateTypeName(string typeName) => GetError(_typeNameErrors, typeName, PathPatternChecks.ValidateTypeName);

    /// <summary>
    /// Gets the warning of a path pattern, see <see cref="PathPatternChecks.GetWarning(string, RegisteredSubject, PathProviderBase)"/>,
    /// or null when it has a wildcard, is invalid, or the root of the graph is not loaded.
    /// </summary>
    public string? GetWarning(string pattern) => ComputeWarning(pattern, PathPatternChecks.GetWarning);

    /// <summary>
    /// Gets the warning of a deny path pattern, see <see cref="PathPatternChecks.GetDenyWarning"/>, or null when it has
    /// a wildcard, is invalid, or the root of the graph is not loaded.
    /// </summary>
    public string? GetDenyWarning(string pattern) => ComputeWarning(pattern, PathPatternChecks.GetDenyWarning);

    /// <summary>
    /// Gets the warnings of the path patterns of <paramref name="role"/>, see
    /// <see cref="PathPatternChecks.GetWarning(AuthorizationRole, RegisteredSubject, PathProviderBase)"/>, or null when the
    /// root of the graph is not loaded.
    /// </summary>
    public string? GetWarnings(AuthorizationRole role) =>
        _rootProvider()?.TryGetRegisteredSubject() is { } root ? PathPatternChecks.GetWarning(role, root, _pathProvider) : null;

    /// <summary>
    /// Gets whether a deny rule matches a member of a known subject, see <see cref="DenyRuleMatcher.Matches"/>, or null
    /// when it does not compile or the root of the graph is not loaded.
    /// </summary>
    public bool? DenyRuleMatchesAnyMember(PermissionRule rule) =>
        _rootProvider() is { } root ? ScanForMatch(rule, root) : null;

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

    private string? GetError(ConcurrentDictionary<string, string?> errors, string value, Func<string, PathProviderBase, string?> validate)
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

    private string? ComputeWarning(string pattern, Func<string, RegisteredSubject, PathProviderBase, string?> getWarning) =>
        !pattern.Contains('*') && Validate(pattern) is null && _rootProvider()?.TryGetRegisteredSubject() is { } root
            ? getWarning(pattern, root, _pathProvider)
            : null;
}
