namespace Namotion.Matter.Generator.Model;

/// <summary>The conformance kind of a data model element: the kind of the first term of its conformance.</summary>
public enum ConformanceKind
{
    /// <summary>The element states no conformance.</summary>
    None,

    /// <summary>The element is mandatory (<c>M</c>).</summary>
    Mandatory,

    /// <summary>The element is optional (<c>O</c>).</summary>
    Optional,

    /// <summary>The element is provisional (<c>P</c>).</summary>
    Provisional,

    /// <summary>The element is deprecated (<c>D</c>).</summary>
    Deprecated,

    /// <summary>The element is not allowed (<c>X</c>).</summary>
    Disallowed,

    /// <summary>The specification text describes the conformance (<c>desc</c>).</summary>
    Described
}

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
