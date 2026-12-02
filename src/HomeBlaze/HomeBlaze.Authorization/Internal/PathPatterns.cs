using System.Collections.Concurrent;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Paths;

namespace HomeBlaze.Authorization.Internal;

/// <summary>
/// Validates path patterns and gives their warnings below the root of the graph, caching both. A cached warning is served
/// while the root and the graph version of the <see cref="GraphObserver"/> it was computed at are current. Thread-safe.
/// </summary>
internal sealed class PathPatterns
{
    private const int MaxCachedPathPatterns = 1024;

    private readonly ISubjectRegistry _registry;
    private readonly Func<IInterceptorSubject?> _rootProvider;
    private readonly PathProviderBase _pathProvider;
    private readonly GraphObserver _graphObserver;

    // The result depends only on the pattern and the path provider; cleared when full, as an editor validates per keystroke.
    private readonly ConcurrentDictionary<string, string?> _errors = new(StringComparer.Ordinal);

    // Each warning with the root and graph version it was computed at, served only while both are current; cleared when full.
    private readonly ConcurrentDictionary<string, (IInterceptorSubject? Root, long GraphVersion, string? Warning)> _warnings = new(StringComparer.Ordinal);

    // As _warnings, for the warnings of deny patterns.
    private readonly ConcurrentDictionary<string, (IInterceptorSubject? Root, long GraphVersion, string? Warning)> _denyWarnings = new(StringComparer.Ordinal);

    // As _warnings, for whether a deny rule, compared by value, matches a member; null when it does not compile.
    private readonly ConcurrentDictionary<PermissionRule, (IInterceptorSubject? Root, long GraphVersion, bool? Matches)> _denyRuleMatches = new();

    public PathPatterns(
        ISubjectRegistry registry, Func<IInterceptorSubject?> rootProvider, PathProviderBase pathProvider, GraphObserver graphObserver)
    {
        _registry = registry;
        _rootProvider = rootProvider;
        _pathProvider = pathProvider;
        _graphObserver = graphObserver;
    }

    /// <summary>Gets why a path pattern is invalid, see <see cref="PathPatternChecks.Validate"/>, or null.</summary>
    public string? Validate(string pattern)
    {
        if (_errors.TryGetValue(pattern, out var error))
        {
            return error;
        }

        error = PathPatternChecks.Validate(pattern, _pathProvider);
        if (_errors.Count >= MaxCachedPathPatterns)
        {
            _errors.Clear();
        }

        return _errors.GetOrAdd(pattern, error);
    }

    /// <summary>
    /// Gets the warning of a path pattern, see <see cref="PathPatternChecks.GetWarning(string, RegisteredSubject, PathProviderBase)"/>,
    /// or null when it has a wildcard, is invalid, or the root of the graph is not loaded.
    /// </summary>
    public string? GetWarning(string pattern) =>
        IsWarnable(pattern) ? GetCachedWarning(_warnings, pattern, PathPatternChecks.GetWarning) : null;

    /// <summary>
    /// Gets the warning of a deny path pattern, see <see cref="PathPatternChecks.GetDenyWarning"/>, or null when it has
    /// a wildcard, is invalid, or the root of the graph is not loaded.
    /// </summary>
    public string? GetDenyWarning(string pattern) =>
        IsWarnable(pattern) ? GetCachedWarning(_denyWarnings, pattern, PathPatternChecks.GetDenyWarning) : null;

    /// <summary>
    /// Gets whether a deny rule matches a member of a known subject, see <see cref="DenyRuleMatcher.Matches"/>, or null
    /// when it does not compile or the root of the graph is not loaded. Computed again only once the root or the graph
    /// changed.
    /// </summary>
    public bool? DenyRuleMatchesAnyMember(PermissionRule rule)
    {
        // The version is read before the root is resolved, so that a change in between leaves the entry stale.
        var graphVersion = _graphObserver.GraphVersion;
        var root = _rootProvider();
        if (_denyRuleMatches.TryGetValue(rule, out var cached) && cached.GraphVersion == graphVersion && ReferenceEquals(cached.Root, root))
        {
            return cached.Matches;
        }

        var matches = root is null ? null : ScanForMatch(rule, root);
        if (_denyRuleMatches.Count >= MaxCachedPathPatterns)
        {
            _denyRuleMatches.Clear();
        }

        _denyRuleMatches[rule] = (root, graphVersion, matches);
        return matches;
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

    private bool IsWarnable(string pattern) => !pattern.Contains('*') && Validate(pattern) is null;

    private string? GetCachedWarning(
        ConcurrentDictionary<string, (IInterceptorSubject? Root, long GraphVersion, string? Warning)> warnings,
        string pattern,
        Func<string, RegisteredSubject, PathProviderBase, string?> getWarning)
    {
        // The version is read before the root is resolved, so that a change in between leaves the entry stale.
        var graphVersion = _graphObserver.GraphVersion;
        var root = _rootProvider();
        if (warnings.TryGetValue(pattern, out var cached) && cached.GraphVersion == graphVersion && ReferenceEquals(cached.Root, root))
        {
            return cached.Warning;
        }

        var warning = root?.TryGetRegisteredSubject() is { } registeredRoot ? getWarning(pattern, registeredRoot, _pathProvider) : null;
        if (warnings.Count >= MaxCachedPathPatterns)
        {
            warnings.Clear();
        }

        warnings[pattern] = (root, graphVersion, warning);
        return warning;
    }
}
