using System.Collections.Concurrent;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Paths;

namespace HomeBlaze.Authorization.Internal;

/// <summary>
/// Validates path patterns (cached per pattern) and computes their warnings against the current graph. Thread-safe.
/// </summary>
internal sealed class PathPatterns
{
    private const int MaxCachedPathPatterns = 1024;

    private readonly Func<IInterceptorSubject?> _rootProvider;
    private readonly PathProviderBase _pathProvider;

    // The result depends only on the pattern and the path provider; cleared when full, as an editor validates per keystroke.
    private readonly ConcurrentDictionary<string, string?> _errors = new(StringComparer.Ordinal);

    public PathPatterns(Func<IInterceptorSubject?> rootProvider, PathProviderBase pathProvider)
    {
        _rootProvider = rootProvider;
        _pathProvider = pathProvider;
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

    private string? ComputeWarning(string pattern, Func<string, RegisteredSubject, PathProviderBase, string?> getWarning) =>
        !pattern.Contains('*') && Validate(pattern) is null && _rootProvider()?.TryGetRegisteredSubject() is { } root
            ? getWarning(pattern, root, _pathProvider)
            : null;
}
