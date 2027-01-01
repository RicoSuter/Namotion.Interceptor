namespace HomeBlaze.Abstractions.Attributes;

/// <summary>
/// Marks a method as a query that returns a result without side effects.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public class QueryAttribute : SubjectMethodAttribute
{
    /// <summary>
    /// If true, the query returns data of other subjects that is not filtered by the roles of the caller, such as the log
    /// entries or the events of every subject. The method is tagged <c>unfiltered</c>, an opt-in tag, besides <c>query</c>:
    /// only a full administrator and an allow rule that names the tag <c>unfiltered</c> in its tags and the action
    /// <c>execute</c> run it, which lets the role read everything the query returns. A method that implements an interface
    /// query or overrides a base class query that sets this keeps it.
    /// </summary>
    public bool IsUnfiltered { get; set; }
}
