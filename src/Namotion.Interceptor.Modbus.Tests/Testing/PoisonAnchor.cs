using System.Collections.Concurrent;

namespace Namotion.Interceptor.Modbus.Tests.Testing;

/// <summary>An anchor whose scope walk throws, which makes every re-evaluation of a wait on it throw.</summary>
internal sealed class PoisonAnchor(IInterceptorSubjectContext context) : IInterceptorSubject
{
    public object SyncRoot { get; } = new();

    public IInterceptorSubjectContext Context { get; } = context;

    public ConcurrentDictionary<(string? property, string key), object?> Data =>
        throw new InvalidOperationException("scope walk is broken");

    public IReadOnlyDictionary<string, SubjectPropertyMetadata> Properties { get; } =
        new Dictionary<string, SubjectPropertyMetadata>();

    public void AddProperties(params IEnumerable<SubjectPropertyMetadata> properties) =>
        throw new NotSupportedException();
}
