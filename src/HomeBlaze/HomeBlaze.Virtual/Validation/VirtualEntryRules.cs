namespace HomeBlaze.Virtual.Validation;

/// <summary>What the entries of one subject type must follow besides the rules they all share.</summary>
/// <param name="SubjectName">How messages name the subject type, such as "virtual subject".</param>
/// <param name="ReservedNames">The names of the properties that the subject type declares itself; no entry may have one.</param>
/// <param name="SourceNames">The names of the sources that JSON entries can read; null when the subject type has no JSON entries.</param>
internal sealed record VirtualEntryRules(
    string SubjectName,
    IReadOnlyCollection<string> ReservedNames,
    IReadOnlyCollection<string>? SourceNames = null);
