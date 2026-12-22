using HomeBlaze.Virtual.Model;

namespace HomeBlaze.Virtual.Validation;

/// <summary>The entries of a subject by name, with the rules of its subject type.</summary>
internal sealed record VirtualEntries(IReadOnlyDictionary<string, VirtualProperty>? Properties, VirtualEntryRules Rules);
