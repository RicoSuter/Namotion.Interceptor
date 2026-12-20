using System.Text.Json;
using HomeBlaze.Virtual.Model;
using Namotion.Interceptor;
using Namotion.Interceptor.Tracking.Derived;

namespace HomeBlaze.Virtual.Http;

/// <summary>
/// The value of a JSON property: the result of its query on the latest answer of its source. One reading loop at a time
/// calls <see cref="Store"/> and <see cref="Publish"/>; the getter of the property reads <see cref="Value"/> from any thread.
/// </summary>
internal sealed class JsonEntry(PropertyReference property, string path, string source, JsonQuery query, VirtualDataType dataType)
{
    // One object, so a reader never sees the value of one answer with the error of another.
    private volatile Result _result = Result.Empty;

    /// <summary>The path of the entry in the tree of its subject.</summary>
    public string Path { get; } = path;

    /// <summary>The name of the source whose answer the entry queries.</summary>
    public string Source { get; } = source;

    /// <summary>The value, or null when the field is missing, null or not usable.</summary>
    public object? Value => _result.Value;

    /// <summary>Why the answer gives no usable value, or null.</summary>
    public string? Error => _result.Error;

    /// <summary>
    /// Evaluates the query on the document and keeps value and error; null clears both. Does not publish. Returns whether the
    /// value changed.
    /// </summary>
    public bool Store(JsonElement? document)
    {
        var result = Result.Empty;
        if (document is { } element)
        {
            result = query.TryEvaluate(element, dataType, out var value, out var error) ? new Result(value, null) : new Result(null, error);
        }

        var previous = _result;
        _result = result;
        return !Equals(previous.Value, result.Value);
    }

    /// <summary>Recalculates the property, so its subscribers see the value that <see cref="Store"/> kept.</summary>
    public void Publish() => property.RecalculateDerivedProperty();

    private sealed record Result(object? Value, string? Error)
    {
        public static readonly Result Empty = new(null, null);
    }
}
