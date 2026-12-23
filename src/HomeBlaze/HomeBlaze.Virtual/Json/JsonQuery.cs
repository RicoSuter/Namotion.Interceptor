using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using HomeBlaze.Virtual.Json.Path;
using HomeBlaze.Virtual.Model;

namespace HomeBlaze.Virtual.Json;

/// <summary>A parsed JSONPath query with the way it combines several values. Can be used by several threads.</summary>
internal sealed class JsonQuery
{
    private readonly VirtualAggregate? _aggregate;

    private JsonQuery(JsonPath path, VirtualAggregate? aggregate)
    {
        Path = path;
        _aggregate = aggregate;
    }

    /// <summary>The path that selects the values.</summary>
    public JsonPath Path { get; }

    /// <summary>
    /// Parses the query. False when the text is not in the JSONPath subset, when the aggregate is not a defined
    /// <see cref="VirtualAggregate"/>, or when there is an aggregate and the path selects at most one value.
    /// </summary>
    public static bool TryParse(
        string text,
        VirtualAggregate? aggregate,
        [NotNullWhen(true)] out JsonQuery? query,
        [NotNullWhen(false)] out string? error)
    {
        query = null;

        if (aggregate is { } value && !Enum.IsDefined(value))
        {
            error = $"The aggregate {value} is not known.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            error = "The query is empty.";
            return false;
        }

        if (!JsonPath.TryParse(text, out var path, out error))
        {
            return false;
        }

        if (aggregate is not null && path.IsSingular)
        {
            error = "The aggregate needs a query that selects several values, such as $.channels[*].power.";
            return false;
        }

        query = new JsonQuery(path, aggregate);
        return true;
    }

    /// <summary>
    /// Selects and combines the values of the document and converts the result. No value and no error when there is
    /// nothing to read. The value never refers to the document.
    /// </summary>
    public bool TryEvaluate(JsonElement document, VirtualDataType dataType, out object? value, [NotNullWhen(false)] out string? error)
    {
        value = null;
        error = null;

        var selection = Path.Select(document);
        if (selection.Error is not null)
        {
            error = selection.Error;
            return false;
        }

        // A missing array gives no value for every aggregate, unlike an empty one, which has a count and a sum of 0.
        if (selection.IsMissing)
        {
            return true;
        }

        if (_aggregate is { } aggregate)
        {
            return JsonAggregation.TryAggregate(selection, aggregate, dataType, out value, out error);
        }

        if (selection.Count > 1)
        {
            error = $"The query finds {selection.Count} values; set aggregate to combine them.";
            return false;
        }

        return selection.Count == 0 || JsonValueConverter.TryConvert(selection[0], dataType, out value, out error);
    }
}
