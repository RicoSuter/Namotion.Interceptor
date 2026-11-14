using System.Collections.Immutable;
using HomeBlaze.Abstractions;
using HomeBlaze.Virtual.Model;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.Virtual.Runtime;

/// <summary>
/// A nested subject of a virtual subject, created from an entry with properties. Not configurable: it is edited and
/// saved with the virtual subject it belongs to.
/// </summary>
[InterceptorSubject]
internal partial class VirtualNode : ITitleProvider, ILifecycleHandler
{
    private readonly IReadOnlyDictionary<string, VirtualProperty> _entries;
    private readonly string _path;
    private readonly ImmutableHashSet<string> _rejected;
    private readonly VirtualRuntime _runtime;

    internal VirtualNode(string name, IReadOnlyDictionary<string, VirtualProperty> entries, string path, ImmutableHashSet<string> rejected, VirtualRuntime runtime)
    {
        Title = name;
        _entries = entries;
        _path = path;
        _rejected = rejected;
        _runtime = runtime;
    }

    /// <summary>The name of the entry the subject was created from.</summary>
    public string Title { get; }

    void ILifecycleHandler.HandleLifecycleChange(SubjectLifecycleChange change)
    {
        if (!ReferenceEquals(change.Subject, this))
        {
            return;
        }

        // A node is added only to a registered subject, so the registry, a lifecycle handler of the context, has placed it.
        if (change.IsContextAttach)
        {
            VirtualPropertyMaterializer.Apply(this.TryGetRegisteredSubject()!, _entries, _path, _rejected, _runtime);
        }
    }
}
