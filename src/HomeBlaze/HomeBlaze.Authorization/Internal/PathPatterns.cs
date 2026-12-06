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

    private readonly Func<IInterceptorSubject?> _rootProvider;
    private readonly PathProviderBase _pathProvider;

    // The result depends only on the value and the path provider; cleared when full, as an editor validates per keystroke.
    private readonly ConcurrentDictionary<string, string?> _pathPatternErrors = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string?> _typeNameErrors = new(StringComparer.Ordinal);

    public PathPatterns(Func<IInterceptorSubject?> rootProvider, PathProviderBase pathProvider)
    {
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
