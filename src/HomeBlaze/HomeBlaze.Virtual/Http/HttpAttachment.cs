using System.Collections.Immutable;
using HomeBlaze.Virtual.Json;

namespace HomeBlaze.Virtual.Http;

/// <summary>
/// What an HTTP subject was configured with when it attached, as an editor can write to its configuration afterwards.
/// </summary>
/// <param name="HasSources">Whether there are sources, valid or not.</param>
/// <param name="SourceIssues">What is wrong with the sources, for the user.</param>
/// <param name="Entries">The JSON entries of all sources.</param>
internal sealed record HttpAttachment(bool HasSources, ImmutableArray<string> SourceIssues, ImmutableArray<JsonEntry> Entries);
