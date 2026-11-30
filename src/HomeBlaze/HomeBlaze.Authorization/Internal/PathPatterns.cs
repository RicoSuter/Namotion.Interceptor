using System.Collections.Concurrent;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Paths;

namespace HomeBlaze.Authorization.Internal;

/// <summary>
/// Validates path patterns and gives their warnings, caching both. A cached warning is served while the graph version
/// of the <see cref="GraphObserver"/> it was computed at is current. Thread-safe.
/// </summary>
internal sealed class PathPatterns
{
    private const int MaxCachedPathPatterns = 1024;

    private readonly ISubjectRegistry _registry;
    private readonly PathProviderBase _pathProvider;
    private readonly GraphObserver _graphObserver;

    // The result depends only on the pattern and the path provider; cleared when full, as an editor validates per keystroke.
    private readonly ConcurrentDictionary<string, string?> _errors = new(StringComparer.Ordinal);

    // Each warning with the graph version it was computed at, served only while that version is current; cleared when full.
    private readonly ConcurrentDictionary<string, (long GraphVersion, string? Warning)> _warnings = new(StringComparer.Ordinal);

    // As _warnings, for the warnings of deny patterns.
    private readonly ConcurrentDictionary<string, (long GraphVersion, string? Warning)> _denyWarnings = new(StringComparer.Ordinal);

    private GraphRoots? _roots;

    public PathPatterns(ISubjectRegistry registry, PathProviderBase pathProvider, GraphObserver graphObserver)
    {
        _registry = registry;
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
    /// Gets the warning of a path pattern, see <see cref="PathPatternChecks.GetWarning(string, List{RegisteredSubject}, PathProviderBase)"/>,
    /// or null when it has a wildcard or is invalid.
    /// </summary>
    public string? GetWarning(string pattern) =>
        IsWarnable(pattern) ? GetCachedWarning(_warnings, pattern, PathPatternChecks.GetWarning) : null;

    /// <summary>
    /// Gets the warning of a deny path pattern, see <see cref="PathPatternChecks.GetDenyWarning"/>, or null when it has
    /// a wildcard or is invalid.
    /// </summary>
    public string? GetDenyWarning(string pattern) =>
        IsWarnable(pattern) ? GetCachedWarning(_denyWarnings, pattern, PathPatternChecks.GetDenyWarning) : null;

    private bool IsWarnable(string pattern) => !pattern.Contains('*') && Validate(pattern) is null;

    private string? GetCachedWarning(
        ConcurrentDictionary<string, (long GraphVersion, string? Warning)> warnings,
        string pattern,
        Func<string, List<RegisteredSubject>, PathProviderBase, string?> getWarning)
    {
        var graphVersion = _graphObserver.GraphVersion;
        if (warnings.TryGetValue(pattern, out var cached) && cached.GraphVersion == graphVersion)
        {
            return cached.Warning;
        }

        var warning = getWarning(pattern, GetRoots(graphVersion), _pathProvider);
        if (warnings.Count >= MaxCachedPathPatterns)
        {
            warnings.Clear();
        }

        warnings[pattern] = (graphVersion, warning);
        return warning;
    }

    private List<RegisteredSubject> GetRoots(long graphVersion)
    {
        var roots = Volatile.Read(ref _roots);
        if (roots is null || roots.GraphVersion != graphVersion)
        {
            roots = new GraphRoots(graphVersion, PathPatternChecks.GetRoots(_registry.KnownSubjects));
            Volatile.Write(ref _roots, roots);
        }

        return roots.Roots;
    }

    private sealed record GraphRoots(long GraphVersion, List<RegisteredSubject> Roots);
}
