using System.Text.Json;
using HomeBlaze.Virtual.Http;
using HomeBlaze.Virtual.Model;
using Namotion.Interceptor;
using Namotion.Interceptor.Tracking.Derived;

namespace HomeBlaze.Virtual.Json;

/// <summary>
/// The value of a JSON property: the result of its query on the latest answer of its source. <see cref="HttpPolling"/>
/// calls <see cref="Keep"/> under its lock; the entry of a list item is also kept once by <c>JsonListItem.Add</c> before
/// polling can reach it, so never on two threads at once. The getter of the property reads <see cref="Value"/> from any thread.
/// </summary>
internal sealed class JsonEntry(PropertyReference property, string path, string source, JsonQuery query, VirtualDataType dataType)
{
    // One object, so a reader never sees the value of one answer with the error of another.
    private volatile JsonEntryResult _result = JsonEntryResult.Empty;

    /// <summary>The path of the entry in the tree of its subject.</summary>
    public string Path { get; } = path;

    /// <summary>The name of the source whose answer the entry queries.</summary>
    public string Source { get; } = source;

    /// <summary>The value, or null when the field is missing, null or not usable.</summary>
    public object? Value => _result.Value;

    /// <summary>Why the answer gives no usable value, or null.</summary>
    public string? Error => _result.Error;

    /// <summary>Evaluates the query on the document, without keeping the result. Can be called from any thread.</summary>
    public JsonEntryResult Evaluate(JsonElement document) =>
        query.TryEvaluate(document, dataType, out var value, out var error) ? new JsonEntryResult(value, null) : new JsonEntryResult(null, error);

    /// <summary>
    /// Keeps the result as the current one, without publishing it. Returns whether the value changed, which says nothing
    /// about a changed error. Not to be called by two threads at once.
    /// </summary>
    public bool Keep(JsonEntryResult result)
    {
        var previous = _result;
        _result = result;
        return !Equals(previous.Value, result.Value);
    }

    /// <summary>Recalculates the property, so its subscribers see the value that <see cref="Keep"/> kept.</summary>
    public void Publish() => property.RecalculateDerivedProperty();
}
