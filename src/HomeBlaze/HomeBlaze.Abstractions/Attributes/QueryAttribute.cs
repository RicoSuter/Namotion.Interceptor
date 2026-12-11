namespace HomeBlaze.Abstractions.Attributes;

/// <summary>
/// Marks a method as a query that returns a result without side effects.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public class QueryAttribute : SubjectMethodAttribute
{
    /// <summary>
    /// If true, the query returns data of other subjects that is not filtered by the roles of the caller, such as the log
    /// entries or the events of every subject. It is not tagged <c>query</c>, so no built-in role but <c>everything</c>
    /// runs it; another role runs it only with an allow rule on its path or type and the action <c>execute</c>, which
    /// lets the role read everything the query returns. A method that implements an interface query or overrides a base
    /// class query that sets this keeps it, also when it runs as an operation.
    /// </summary>
    public bool IsUnfiltered { get; set; }
}
