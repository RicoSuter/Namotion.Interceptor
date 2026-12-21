using HomeBlaze.Virtual.Runtime;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Virtual.Lists;

/// <summary>
/// A dynamic property of a subject that holds the nodes of a list by key. Assigning the dictionary writes through the
/// interceptors, so the registry and the lifecycle attach the new nodes and detach the removed ones.
/// </summary>
internal sealed class VirtualListProperty
{
    private static readonly IReadOnlyDictionary<string, VirtualNode> NoChildren = new Dictionary<string, VirtualNode>(StringComparer.Ordinal);

    private IReadOnlyDictionary<string, VirtualNode> _children = NoChildren;

    private VirtualListProperty(RegisteredSubject subject, string name, Attribute[] attributes)
    {
        Property = subject.AddProperty(
            name,
            typeof(IReadOnlyDictionary<string, VirtualNode>),
            _ => Children,
            (_, value) => Volatile.Write(ref _children, (IReadOnlyDictionary<string, VirtualNode>)value!),
            attributes);
    }

    /// <summary>The property of the subject.</summary>
    public RegisteredSubjectProperty Property { get; }

    /// <summary>The dictionary the property holds now.</summary>
    public IReadOnlyDictionary<string, VirtualNode> Children => Volatile.Read(ref _children);

    /// <summary>Adds the property to the subject with an empty dictionary.</summary>
    public static VirtualListProperty Add(RegisteredSubject subject, string name, Attribute[] attributes) =>
        new(subject, name, attributes);

    /// <summary>Replaces the dictionary through the interceptors. Never call it under the polling lock.</summary>
    public void Assign(IReadOnlyDictionary<string, VirtualNode> children) => Property.SetValue(children);
}
