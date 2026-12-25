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
