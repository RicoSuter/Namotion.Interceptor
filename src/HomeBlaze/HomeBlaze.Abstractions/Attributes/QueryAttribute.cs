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
    /// class query that sets this keeps it. Such a method must be a query: one marked <c>[Operation]</c>, or one that runs as
    /// an operation because it implements or overrides an operation that requires confirmation, administration or a user
    /// interface, throws an <see cref="InvalidOperationException"/> when its subject attaches.
    /// </summary>
    public bool IsUnfiltered { get; set; }
}
