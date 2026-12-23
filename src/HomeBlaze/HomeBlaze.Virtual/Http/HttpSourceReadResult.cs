using System.Collections.Immutable;
using System.Text.Json;
using HomeBlaze.Virtual.Dictionaries;
using HomeBlaze.Virtual.Json;

namespace HomeBlaze.Virtual.Http;

/// <summary>
/// What one read of a source gives its JSON entries and dictionaries: one result per entry and per dictionary, in their
/// order, or why the read failed. Does not depend on the document it was evaluated on.
/// </summary>
internal sealed class HttpSourceReadResult
{
    /// <summary>No answer, as before the first read: empties the entries and the values of the children of the dictionaries.</summary>
    public static readonly HttpSourceReadResult None = new(default, default, null, null);

    private readonly ImmutableArray<JsonEntryResult> _entryResults;
    private readonly ImmutableArray<JsonDictionaryResult> _dictionaryResults;

    private HttpSourceReadResult(
        ImmutableArray<JsonEntryResult> entryResults, ImmutableArray<JsonDictionaryResult> dictionaryResults, string? error, string? stackTrace)
    {
        _entryResults = entryResults;
        _dictionaryResults = dictionaryResults;
        Error = error;
        StackTrace = stackTrace;
    }

    /// <summary>Why the read failed, or null.</summary>
    public string? Error { get; }

    /// <summary>The stack trace of an unexpected exception of a failed read, or null.</summary>
    public string? StackTrace { get; }

    /// <summary>Evaluates the entries and dictionaries on the answer while its document is alive.</summary>
    public static HttpSourceReadResult Evaluate(JsonElement root, ImmutableArray<JsonEntry> entries, ImmutableArray<JsonDictionary> dictionaries) =>
        new([.. entries.Select(entry => entry.Evaluate(root))], [.. dictionaries.Select(dictionary => dictionary.Evaluate(root))], null, null);

    /// <summary>A read that failed.</summary>
    /// <param name="error">Why the read failed, for the user and without the URL of the source.</param>
    /// <param name="stackTrace">The stack trace of an unexpected exception, or null.</param>
    public static HttpSourceReadResult Failed(string error, string? stackTrace) => new(default, default, error, stackTrace);

    /// <summary>
    /// Keeps the results in the entries and dictionaries the read was evaluated for, or none without an answer, without
    /// publishing them. Adds the entries whose value changed.
    /// </summary>
    public void Keep(ImmutableArray<JsonEntry> entries, ImmutableArray<JsonDictionary> dictionaries, ref List<JsonEntry>? changedEntries)
    {
        for (var index = 0; index < entries.Length; index++)
        {
            if (entries[index].Keep(_entryResults.IsDefault ? JsonEntryResult.Empty : _entryResults[index]))
            {
                (changedEntries ??= []).Add(entries[index]);
            }
        }

        for (var index = 0; index < dictionaries.Length; index++)
        {
            dictionaries[index].Keep(GetDictionaryResult(index), ref changedEntries);
        }
    }

    /// <summary>The result of the dictionary at the index, the empty one without an answer.</summary>
    public JsonDictionaryResult GetDictionaryResult(int index) =>
        _dictionaryResults.IsDefault ? JsonDictionaryResult.Empty : _dictionaryResults[index];
}
