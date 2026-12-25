namespace Namotion.Matter.Generator.Model;

/// <summary>
/// The conformance of a data model element. A list of alternatives, such as <c>LT, O</c>, takes the kind of its first
/// alternative and is conditional.
/// </summary>
/// <param name="Kind">The conformance kind.</param>
/// <param name="IsConditional">Whether the conformance depends on features, attributes or other conditions.</param>
public sealed record Conformance(ConformanceKind Kind, bool IsConditional)
{
    /// <summary>Gets the conformance of an element that states none.</summary>
    public static Conformance None { get; } = new(ConformanceKind.None, false);

    /// <summary>Gets whether the element is always present: mandatory without condition.</summary>
    public bool IsAlwaysMandatory => Kind == ConformanceKind.Mandatory && !IsConditional;
}
