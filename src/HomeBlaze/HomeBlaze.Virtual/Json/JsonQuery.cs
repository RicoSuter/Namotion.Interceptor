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
    /// Parses the query. False when the text is not in the JSONPath subset, or when <see cref="GetAggregateError"/> has
    /// an error for the aggregate.
    /// </summary>
    public static bool TryParse(
        string text,
        VirtualAggregate? aggregate,
        [NotNullWhen(true)] out JsonQuery? query,
        [NotNullWhen(false)] out string? error)
    {
        query = null;

        if (string.IsNullOrWhiteSpace(text))
        {
            error = "The query is empty.";
            return false;
        }

        if (!JsonPath.TryParse(text, out var path, out error))
        {
            return false;
        }

        error = GetAggregateError(path, aggregate);
        if (error is not null)
        {
            return false;
        }

        query = new JsonQuery(path, aggregate);
        return true;
    }

    /// <summary>
    /// Gets why the path cannot have the aggregate, or null when it can: the aggregate is not a defined
    /// <see cref="VirtualAggregate"/>, or the path selects at most one value.
    /// </summary>
    public static string? GetAggregateError(JsonPath path, VirtualAggregate? aggregate) => aggregate switch
    {
        null => null,
        { } value when !Enum.IsDefined(value) => $"The aggregate {value} is not known.",
        _ when path.IsSingular => "The aggregate needs a query that selects several values, such as $.channels[*].power.",
        _ => null
    };

    /// <summary>
    /// Selects and combines the values of the document and converts the result. <see cref="JsonEntryResult.Empty"/> when
    /// there is nothing to read. The value never refers to the document.
    /// </summary>
    public JsonEntryResult Evaluate(JsonElement document, VirtualDataType dataType)
    {
        var selection = Path.Select(document);
        if (selection.Error is not null)
        {
            return new JsonEntryResult(null, selection.Error);
        }

        // A missing array gives no value for every aggregate, unlike an empty one, which has a count and a sum of 0.
        if (selection.IsMissing)
        {
            return JsonEntryResult.Empty;
        }

        object? value;
        string? error;
        if (_aggregate is { } aggregate)
        {
            if (!JsonAggregation.TryAggregate(selection, aggregate, dataType, out value, out error))
            {
                return new JsonEntryResult(null, error);
            }
        }
        else if (selection.Count > 1)
        {
            return new JsonEntryResult(null, $"The query finds {selection.Count} values; set aggregate to combine them.");
        }
        else if (selection.Count == 0)
        {
            return JsonEntryResult.Empty;
        }
        else if (!JsonValueConverter.TryConvert(selection[0], dataType, out value, out error))
        {
            return new JsonEntryResult(null, error);
        }

        return value is null ? JsonEntryResult.Empty : new JsonEntryResult(value, null);
    }
}
