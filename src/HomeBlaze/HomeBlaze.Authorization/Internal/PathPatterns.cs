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

    private readonly Func<IInterceptorSubject?> _rootProvider;
    private readonly PathProviderBase _pathProvider;
    private readonly GraphObserver _graphObserver;

    // The result depends only on the pattern and the path provider; cleared when full, as an editor validates per keystroke.
    private readonly ConcurrentDictionary<string, string?> _errors = new(StringComparer.Ordinal);

    // Each warning with the root and graph version it was computed at, served only while both are current; cleared when full.
    private readonly ConcurrentDictionary<string, (IInterceptorSubject? Root, long GraphVersion, string? Warning)> _warnings = new(StringComparer.Ordinal);

    // As _warnings, for the warnings of deny patterns.
    private readonly ConcurrentDictionary<string, (IInterceptorSubject? Root, long GraphVersion, string? Warning)> _denyWarnings = new(StringComparer.Ordinal);

    public PathPatterns(Func<IInterceptorSubject?> rootProvider, PathProviderBase pathProvider, GraphObserver graphObserver)
    {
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
    /// Gets the warnings of the path patterns of <paramref name="role"/>, see <see cref="GetWarning(string)"/>, joined by
    /// <see cref="PathPatternChecks.JoinWarnings"/>, or null.
    /// </summary>
    public string? GetWarnings(AuthorizationRole role) => PathPatternChecks.JoinWarnings(role, GetWarning);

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
