using Namotion.Interceptor;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Services;

/// <summary>
/// Whether the caller of the current async flow may read a property, and the value it is shown, for values that reach
/// the caller indirectly, such as the expressions of a page, and whether it may read a subject that a path leads to, such
/// as a reference of a page layout. Code that shows such a value to a caller treats a property the check refuses as
/// missing and shows <see cref="GetValue"/>, and code that tells a caller whether a path leads to a subject treats a
/// subject the check refuses as missing. Without a scope on the flow every property and subject may be read and every
/// value is shown as it is.
/// </summary>
public static class PropertyReadAccess
{
    private static readonly AsyncLocal<Access?> AccessOnFlow = new();

    /// <summary>Whether the property may be read on the current flow.</summary>
    /// <param name="property">The property whose value would be shown.</param>
    public static bool CanRead(RegisteredSubjectProperty property) => AccessOnFlow.Value?.CanRead?.Invoke(property) ?? true;

    /// <summary>
    /// Gets the value of the property as it is shown on the current flow: its value after the value transformation of the
    /// scope, such as one that leaves out what the caller may not read. Call it only for a property
    /// <see cref="CanRead"/> allows.
    /// </summary>
    /// <param name="property">The property whose value is shown.</param>
    public static object? GetValue(RegisteredSubjectProperty property)
    {
        var value = property.GetValue();
        return AccessOnFlow.Value?.TransformValue is { } transformValue ? transformValue(property, value) : value;
    }

    /// <summary>Whether the subject that a path leads to may be read on the current flow.</summary>
    /// <param name="path">The absolute path, as it is spelled, that leads to the subject; null when none can be built,
    /// which a subject check refuses.</param>
    /// <param name="subject">The subject the path leads to.</param>
    public static bool CanReadSubject(string? path, IInterceptorSubject subject) =>
        AccessOnFlow.Value?.CanReadSubject is not { } canReadSubject || (path is not null && canReadSubject(path, subject));

    /// <summary>
    /// Sets the read checks and the value transformation of the current flow until the returned scope is disposed, which
    /// restores those before it. A caller that reads for someone sets them either way, so that those of the flow it runs
    /// on never carry over.
    /// </summary>
    /// <param name="canRead">Whether a property may be read; called concurrently and must not throw. Null allows every property.</param>
    /// <param name="transformValue">Gets the value shown for a readable property from its value; called concurrently and
    /// must not throw. Null shows every value as it is.</param>
    /// <param name="canReadSubject">Whether the subject that an absolute path leads to may be read at that path; called
    /// concurrently and must not throw. Null allows every subject.</param>
    public static IDisposable Enter(
        Func<RegisteredSubjectProperty, bool>? canRead,
        Func<RegisteredSubjectProperty, object?, object?>? transformValue = null,
        Func<string, IInterceptorSubject, bool>? canReadSubject = null)
    {
        var previous = AccessOnFlow.Value;
        AccessOnFlow.Value = canRead is null && transformValue is null && canReadSubject is null
            ? null
            : new Access(canRead, transformValue, canReadSubject);
        return new Scope(previous);
    }

    private sealed record Access(
        Func<RegisteredSubjectProperty, bool>? CanRead,
        Func<RegisteredSubjectProperty, object?, object?>? TransformValue,
        Func<string, IInterceptorSubject, bool>? CanReadSubject);

    private sealed class Scope(Access? previous) : IDisposable
    {
        public void Dispose() => AccessOnFlow.Value = previous;
    }
}
