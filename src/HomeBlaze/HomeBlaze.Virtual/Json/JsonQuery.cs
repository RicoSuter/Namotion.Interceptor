using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using JsonCons.JmesPath;
using HomeBlaze.Virtual.Model;

namespace HomeBlaze.Virtual.Json;

/// <summary>A parsed JMESPath query. The only place that uses the JMESPath package. Can be used by several threads.</summary>
internal sealed class JsonQuery
{
    private readonly JsonTransformer _transformer;

    private JsonQuery(JsonTransformer transformer)
    {
        _transformer = transformer;
    }

    /// <summary>Parses the query. Syntax errors and unknown functions are found here.</summary>
    public static bool TryParse(string text, [NotNullWhen(true)] out JsonQuery? query, [NotNullWhen(false)] out string? error)
    {
        query = null;

        if (string.IsNullOrWhiteSpace(text))
        {
            error = "The query is empty.";
            return false;
        }

        try
        {
            query = new JsonQuery(JsonTransformer.Parse(text));
            error = null;
            return true;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            error = $"The query is not valid: {exception.Message}";
            return false;
        }
    }

    /// <summary>Evaluates the query on the document and converts the result. Never throws. A null result is no value and no error.</summary>
    public bool TryEvaluate(JsonElement document, VirtualDataType dataType, out object? value, [NotNullWhen(false)] out string? error)
    {
        value = null;

        JsonDocument result;
        try
        {
            result = _transformer.Transform(document);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            error = "The query could not be applied to the answer.";
            return false;
        }

        using (result)
        {
            return JsonValueConverter.TryConvert(result.RootElement, dataType, out value, out error);
        }
    }
}
