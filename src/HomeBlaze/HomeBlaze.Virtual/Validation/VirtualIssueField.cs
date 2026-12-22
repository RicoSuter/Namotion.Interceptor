namespace HomeBlaze.Virtual.Validation;

/// <summary>The field of an entry or of a source that a <see cref="VirtualPropertyIssue"/> is about.</summary>
public enum VirtualIssueField
{
    /// <summary>No single field: the entry as a whole, such as a dictionary without item entries.</summary>
    Entry,

    /// <summary>The name of the entry or of the source.</summary>
    Name,

    /// <summary>What the entry is: an expression, a path, a JSON query, a nested subject or a dictionary.</summary>
    Kind,

    /// <summary>
    /// What gives the value: the expression, the path or the JSON query of the entry; for a dictionary, the query that
    /// selects its items.
    /// </summary>
    Value,

    /// <summary>The data type of the entry.</summary>
    DataType,

    /// <summary>The source that a JSON entry or a dictionary reads.</summary>
    Source,

    /// <summary>The key of a dictionary.</summary>
    Key,

    /// <summary>The aggregate of a JSON entry.</summary>
    Aggregate,

    /// <summary>The URL of a source.</summary>
    Url,

    /// <summary>The interval of a source.</summary>
    Interval
}
