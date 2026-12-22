namespace HomeBlaze.Virtual.Validation;

/// <summary>
/// An entry that does not apply, by its path in the tree, such as <c>Pv/Power@Maximum</c>, or a source that does not, by
/// its name, with the field the issue is about.
/// </summary>
public sealed record VirtualPropertyIssue(string Path, VirtualIssueField Field, string Message);
