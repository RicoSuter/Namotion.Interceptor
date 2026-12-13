using Namotion.Interceptor.Registry.Abstractions;

namespace Namotion.Interceptor.Authorization;

/// <summary>
/// The answer of <see cref="AuthorizationPolicy.ExplainReadable(RegisteredSubject)"/>: whether the subject is readable,
/// whether it is reachable, and otherwise why not.
/// </summary>
/// <remarks>
/// The answer holds for one instant of the graph. While the registry keeps changing, and for an instance that the
/// registry of its context does not hold, it fails closed: not readable, not reachable, with no readable member and no
/// denied property.
/// </remarks>
public readonly record struct ReadDecision
{
    internal ReadDecision(bool isReadable, bool isReachable, bool hasReadableMember, RegisteredSubjectProperty? deniedProperty)
    {
        IsReadable = isReadable;
        IsReachable = isReachable;
        HasReadableMember = hasReadableMember;
        DeniedProperty = deniedProperty;
    }

    /// <summary>Gets whether at least one member is readable and the subject is reachable.</summary>
    public bool IsReadable { get; }

    /// <summary>
    /// Gets whether the subject is reachable from the configured root through readable subject-holding properties,
    /// whether or not any of its members is readable.
    /// </summary>
    public bool IsReachable { get; }

    /// <summary>Gets whether at least one member is readable.</summary>
    public bool HasReadableMember { get; }

    /// <summary>
    /// Gets, when the subject is not reachable, a subject-holding property on the way that is not readable; null when the
    /// subject is reachable or when the walk to the configured root meets no unreadable link, as for subjects that only
    /// hold each other in a cycle that does not reach it.
    /// </summary>
    public RegisteredSubjectProperty? DeniedProperty { get; }
}
