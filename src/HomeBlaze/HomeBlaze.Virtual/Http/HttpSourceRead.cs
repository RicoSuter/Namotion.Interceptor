using System.Collections.Immutable;
using System.Text.Json;
using HomeBlaze.Virtual.Json;
using HomeBlaze.Virtual.Lists;

namespace HomeBlaze.Virtual.Http;

/// <summary>
/// What one read of a source gives its JSON entries and lists: one result per entry and per list, in their order, or why
/// the read failed. Does not depend on the document it was evaluated on.
/// </summary>
internal sealed class HttpSourceRead
{
    /// <summary>No answer, as before the first read: empties the entries and the values of the children of the lists.</summary>
    public static readonly HttpSourceRead None = new(default, default, null, null);

    private readonly ImmutableArray<JsonEntryResult> _entryResults;
    private readonly ImmutableArray<JsonListResult> _listResults;

    private HttpSourceRead(ImmutableArray<JsonEntryResult> entryResults, ImmutableArray<JsonListResult> listResults, string? error, string? stackTrace)
    {
        _entryResults = entryResults;
        _listResults = listResults;
        Error = error;
        StackTrace = stackTrace;
    }

    /// <summary>Why the read failed, or null.</summary>
    public string? Error { get; }

    /// <summary>The stack trace of an unexpected exception of a failed read, or null.</summary>
    public string? StackTrace { get; }

    /// <summary>Evaluates the entries and lists on the answer while its document is alive.</summary>
    public static HttpSourceRead Evaluate(JsonElement root, ImmutableArray<JsonEntry> entries, ImmutableArray<JsonList> lists) =>
        new([.. entries.Select(entry => entry.Evaluate(root))], [.. lists.Select(list => list.Evaluate(root))], null, null);

    /// <summary>A read that failed.</summary>
    /// <param name="error">Why the read failed, for the user and without the URL of the source.</param>
    /// <param name="stackTrace">The stack trace of an unexpected exception, or null.</param>
    public static HttpSourceRead Failed(string error, string? stackTrace) => new(default, default, error, stackTrace);

    /// <summary>
    /// Keeps the results in the entries and lists the read was evaluated for, or none without an answer, without publishing
    /// them. Adds the entries whose value changed. Only under the polling lock.
    /// </summary>
    public void Keep(ImmutableArray<JsonEntry> entries, ImmutableArray<JsonList> lists, ref List<JsonEntry>? changedEntries)
    {
        for (var index = 0; index < entries.Length; index++)
        {
            if (entries[index].Keep(_entryResults.IsDefault ? JsonEntryResult.Empty : _entryResults[index]))
            {
                (changedEntries ??= []).Add(entries[index]);
            }
        }

        for (var index = 0; index < lists.Length; index++)
        {
            lists[index].Keep(GetListResult(index), ref changedEntries);
        }
    }

    /// <summary>The result of the list at the index, the empty one without an answer.</summary>
    public JsonListResult GetListResult(int index) => _listResults.IsDefault ? JsonListResult.Empty : _listResults[index];
}
