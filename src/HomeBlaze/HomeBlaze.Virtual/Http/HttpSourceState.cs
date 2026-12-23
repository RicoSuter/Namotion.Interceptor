namespace HomeBlaze.Virtual.Http;

/// <summary>How reading a source goes.</summary>
/// <param name="Name">The name of the source.</param>
/// <param name="HasSucceeded">Whether the last read succeeded; null when the source was not read yet.</param>
/// <param name="Error">Why the last read failed, for the user and without the URL of the source, or null.</param>
/// <param name="LastSuccess">When the source was last read successfully, or null.</param>
internal sealed record HttpSourceState(string Name, bool? HasSucceeded, string? Error, DateTimeOffset? LastSuccess);
