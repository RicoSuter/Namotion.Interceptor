using System.Collections.Immutable;
using HomeBlaze.Abstractions;
using HomeBlaze.Virtual.Dictionaries;
using HomeBlaze.Virtual.Model;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.Virtual.Runtime;

/// <summary>
/// A nested subject of a virtual subject, created from an entry with properties or as a child of a dictionary. Not
/// configurable: it is edited and saved with the virtual subject it belongs to.
/// </summary>
[InterceptorSubject]
internal partial class VirtualNode : ITitleProvider, ILifecycleHandler
{
    private readonly IReadOnlyDictionary<string, VirtualProperty> _entries;
    private readonly string _path;
    private readonly ImmutableHashSet<string> _rejected;
    private readonly VirtualRuntime _runtime;

    internal VirtualNode(
        string name,
        IReadOnlyDictionary<string, VirtualProperty> entries,
        string path,
        ImmutableHashSet<string> rejected,
        VirtualRuntime runtime,
        JsonDictionaryItem? item = null)
    {
        Title = name;
        _entries = entries;
        _path = path;
        _rejected = rejected;
        _runtime = runtime;
        Item = item;
    }

    /// <summary>The name of the entry the subject was created from, or the key of the child of a dictionary.</summary>
    public string Title { get; }

    /// <summary>The JSON entries of the child of a dictionary, or null for a nested subject.</summary>
    internal JsonDictionaryItem? Item { get; }

    void ILifecycleHandler.HandleLifecycleChange(SubjectLifecycleChange change)
    {
        if (!ReferenceEquals(change.Subject, this))
        {
            return;
        }

        // Without a registry when a dictionary assigns the node while its parent is detached; the node materializes on its next attach.
        if (change.IsContextAttach && this.TryGetRegisteredSubject() is { } registered)
        {
            VirtualPropertyMaterializer.Apply(registered, _entries, _path, _rejected, _runtime, Item);
        }
    }
}
