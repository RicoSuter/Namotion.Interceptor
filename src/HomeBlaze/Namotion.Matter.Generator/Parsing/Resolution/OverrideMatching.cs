namespace Namotion.Matter.Generator.Parsing.Resolution;

/// <summary>Fails generation on entries of <c>overrides.json</c> that match nothing.</summary>
internal static class OverrideMatching
{
    /// <exception cref="InvalidDataException">An entry is not in <paramref name="matched"/>; the message names every such entry.</exception>
    public static void EnsureMatched(IEnumerable<string> entries, IReadOnlySet<string> matched, string kind, string target)
    {
        var unmatched = entries.Where(entry => !matched.Contains(entry)).Order(StringComparer.Ordinal).Select(entry => $"'{entry}'").ToArray();
        if (unmatched.Length == 1)
        {
            throw new InvalidDataException($"The {kind} {unmatched[0]} in overrides.json matches no {target} of the data model.");
        }

        if (unmatched.Length > 1)
        {
            throw new InvalidDataException($"The {kind}s {string.Join(", ", unmatched)} in overrides.json match no {target} of the data model.");
        }
    }
}
