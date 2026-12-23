namespace HomeBlaze.Virtual.Blazor.Editing;

/// <summary>What an entry of the draft is.</summary>
internal enum VirtualEntryKind
{
    /// <summary>A nested subject with entries of its own.</summary>
    Subject,

    /// <summary>A read-only property computed by an expression.</summary>
    Expression,

    /// <summary>A property that reads and writes another property.</summary>
    Binding,

    /// <summary>A read-only property that adds up an expression over time.</summary>
    Integral,

    /// <summary>A read-only property that takes its value from the JSON answer of a source of an HTTP subject.</summary>
    Json,

    /// <summary>A dictionary of an HTTP subject: the items its query selects become child subjects, named by their key.</summary>
    Dictionary
}
