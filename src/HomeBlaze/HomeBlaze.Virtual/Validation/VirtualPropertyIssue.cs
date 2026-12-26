namespace HomeBlaze.Virtual.Validation;

/// <summary>
/// An entry that does not apply, by its path in the tree, such as <c>Pv/Power@Maximum</c>, or a source that does not, by
/// its name, with the field the issue is about.
/// </summary>
public sealed record VirtualPropertyIssue(string Path, VirtualIssueField Field, string Message)
{
    /// <summary>
    /// Gets the path and the message for a list of issues, with the field where the message alone does not tell it, as a
    /// parse error of the key of a dictionary reads like one of its query: <c>Channels (key): ...</c>.
    /// </summary>
    public string ToText() => Field == VirtualIssueField.Key ? $"{Path} (key): {Message}" : $"{Path}: {Message}";
}
