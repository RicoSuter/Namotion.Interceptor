using System.Collections.Immutable;
using System.Text.Json;
using HomeBlaze.Virtual.Json;

namespace HomeBlaze.Virtual.Http;

/// <summary>
/// What one read of a source gives its JSON entries: one result per entry, in their order, or why the read failed. Does
/// not depend on the document it was evaluated on.
/// </summary>
internal sealed class HttpSourceReadResult
{
    /// <summary>No answer, as before the first read: empties the entries.</summary>
    public static readonly HttpSourceReadResult None = new(default, null, null);

    private readonly ImmutableArray<JsonEntryResult> _entryResults;

    private HttpSourceReadResult(ImmutableArray<JsonEntryResult> entryResults, string? error, string? stackTrace)
    {
        _entryResults = entryResults;
        Error = error;
        StackTrace = stackTrace;
    }

    /// <summary>Why the read failed, or null.</summary>
    public string? Error { get; }

    /// <summary>The stack trace of an unexpected exception of a failed read, or null.</summary>
    public string? StackTrace { get; }

    /// <summary>Evaluates the entries on the answer while its document is alive.</summary>
    public static HttpSourceReadResult Evaluate(JsonElement root, ImmutableArray<JsonEntry> entries) =>
        new([.. entries.Select(entry => entry.Evaluate(root))], null, null);

    /// <summary>A read that failed.</summary>
    /// <param name="error">Why the read failed, for the user and without the URL of the source.</param>
    /// <param name="stackTrace">The stack trace of an unexpected exception, or null.</param>
    public static HttpSourceReadResult Failed(string error, string? stackTrace) => new(default, error, stackTrace);

    /// <summary>
    /// Keeps the results in the entries the read was evaluated for, or none without an answer, without publishing them.
    /// Adds the entries whose value changed.
    /// </summary>
    public void Keep(ImmutableArray<JsonEntry> entries, ref List<JsonEntry>? changedEntries)
    {
        for (var index = 0; index < entries.Length; index++)
        {
            if (entries[index].Keep(_entryResults.IsDefault ? JsonEntryResult.Empty : _entryResults[index]))
            {
                (changedEntries ??= []).Add(entries[index]);
            }
        }
    }
}
