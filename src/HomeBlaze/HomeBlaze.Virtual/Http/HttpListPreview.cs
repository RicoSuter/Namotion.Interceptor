namespace HomeBlaze.Virtual.Http;

/// <summary>What a list query finds in an answer, for the editor of an HTTP subject.</summary>
/// <param name="Keys">The keys of the items that become children, in answer order.</param>
/// <param name="Skipped">What was skipped, such as "2 items without a usable key", or null when nothing was.</param>
public sealed record HttpListPreview(IReadOnlyList<string> Keys, string? Skipped);
