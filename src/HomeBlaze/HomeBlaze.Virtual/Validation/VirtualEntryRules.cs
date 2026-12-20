namespace HomeBlaze.Virtual.Validation;

/// <summary>What the entries of one subject type must follow besides the rules they all share.</summary>
/// <param name="SubjectName">How messages name the subject type, such as "virtual subject".</param>
/// <param name="ReservedNames">The names of the properties that the subject type declares itself; no entry may have one.</param>
public sealed record VirtualEntryRules(string SubjectName, IReadOnlyCollection<string> ReservedNames);
