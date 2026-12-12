using Namotion.Interceptor.Registry.Abstractions;

namespace Namotion.Interceptor.Authorization;

/// <summary>
/// The answer of <see cref="AuthorizationPolicy.ExplainVisibility(RegisteredSubject)"/>: whether the subject is
/// visible, and otherwise why.
/// </summary>
/// <remarks>
/// The answer holds for one instant of the graph. While the registry keeps changing, and for an instance that the
/// registry of its context does not hold, it fails closed: hidden, with no readable member and no denied property.
/// </remarks>
public readonly record struct VisibilityDecision
{
    internal VisibilityDecision(bool isVisible, bool hasReadableMember, RegisteredSubjectProperty? deniedProperty)
    {
        IsVisible = isVisible;
        HasReadableMember = hasReadableMember;
        DeniedProperty = deniedProperty;
    }

    /// <summary>Gets whether at least one member is readable and the subject is reachable from the configured root through readable subject-holding properties.</summary>
    public bool IsVisible { get; }

    /// <summary>Gets whether at least one member is readable.</summary>
    public bool HasReadableMember { get; }

    /// <summary>
    /// Gets, when the subject has a readable member but is not reachable, a subject-holding property on the way that is
    /// not readable; null when the subject is visible or when the walk to the configured root meets no unreadable link,
    /// as for subjects that only hold each other in a cycle that does not reach it.
    /// </summary>
    public RegisteredSubjectProperty? DeniedProperty { get; }
}
