using System.Collections.Frozen;
using HomeBlaze.Virtual.Runtime;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Virtual.Dictionaries;

/// <summary>
/// A dynamic property of a subject that holds the nodes of a dictionary by key. The property has no setter, so it is
/// read-only from outside. Assigning the dictionary writes through the interceptors, so the registry and the lifecycle
/// attach the new nodes and detach the removed ones.
/// </summary>
internal sealed class VirtualDictionaryProperty
{
    private readonly RegisteredSubjectProperty _property;
    private readonly Action<IInterceptorSubject, object?> _writeChildren;
    private IReadOnlyDictionary<string, VirtualNode> _children = FrozenDictionary<string, VirtualNode>.Empty;

    private VirtualDictionaryProperty(RegisteredSubject subject, string name, Attribute[] attributes)
    {
        _writeChildren = (_, value) => Volatile.Write(ref _children, (IReadOnlyDictionary<string, VirtualNode>)value!);
        _property = subject.AddProperty(name, typeof(IReadOnlyDictionary<string, VirtualNode>), _ => Children, null, attributes);
    }

    /// <summary>The dictionary the property holds now.</summary>
    public IReadOnlyDictionary<string, VirtualNode> Children => Volatile.Read(ref _children);

    /// <summary>Adds the property to the subject with an empty dictionary.</summary>
    public static VirtualDictionaryProperty Add(RegisteredSubject subject, string name, Attribute[] attributes) =>
        new(subject, name, attributes);

    /// <summary>Replaces the dictionary through the interceptors, which takes the lifecycle lock.</summary>
    public void Assign(IReadOnlyDictionary<string, VirtualNode> children) =>
        _property.Reference.SetPropertyValueWithInterception(children, Children, _writeChildren);
}
