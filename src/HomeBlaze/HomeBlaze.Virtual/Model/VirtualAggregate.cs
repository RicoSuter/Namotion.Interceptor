namespace HomeBlaze.Virtual.Model;

/// <summary>How the several values a query selects are combined into one. Null values are skipped.</summary>
public enum VirtualAggregate
{
    /// <summary>The number of selected values that are not null; 0 when there are none.</summary>
    Count,

    /// <summary>The sum of the selected numbers; 0 when there are none. A value that is not a number is an error.</summary>
    Sum,

    /// <summary>The smallest selected number; no value when there are none. A value that is not a number is an error.</summary>
    Minimum,

    /// <summary>The largest selected number; no value when there are none. A value that is not a number is an error.</summary>
    Maximum,

    /// <summary>The first selected value that is not null, in document order; no value when there is none.</summary>
    First
}
