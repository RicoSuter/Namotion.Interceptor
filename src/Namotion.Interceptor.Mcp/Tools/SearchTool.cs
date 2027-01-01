using System.Text.Json;
using Namotion.Interceptor.Mcp.Models;
using Namotion.Interceptor.Registry.Abstractions;

namespace Namotion.Interceptor.Mcp.Tools;

/// <summary>
/// Creates the "search" tool for flat search across all known subjects.
/// </summary>
internal class SearchTool
{
    private readonly Func<IInterceptorSubject> _rootSubjectProvider;
    private readonly McpServerConfiguration _configuration;

    public SearchTool(Func<IInterceptorSubject> rootSubjectProvider, McpServerConfiguration configuration)
    {
        _rootSubjectProvider = rootSubjectProvider;
        _configuration = configuration;
    }

    private static readonly JsonElement Schema = JsonSerializer.SerializeToElement(new
    {
        type = "object",
        properties = new
        {
            format = new { type = "string", @enum = new[] { "text", "json" }, description = "Output format: 'text' (default) for LLM-readable overview, 'json' for exact structured data" },
            types = new { type = "array", items = new { type = "string" }, description = "Filter by type/interface names (short or full). Use list_types first to discover the correct names." },
            includeProperties = new { type = "boolean", description = "Include property values (default: false)" },
            includeAttributes = new { type = "boolean", description = "Include registry attributes on properties (default: false)" },
            includeMethods = new { type = "boolean", description = "Include $methods in subject nodes (default: false)" },
            includeInterfaces = new { type = "boolean", description = "Include $interfaces in subject nodes (default: false)" },
            maxSubjects = new { type = "integer", description = "Maximum subjects to return (default: server limit)" },
            excludeTypes = new { type = "array", items = new { type = "string" }, description = "Exclude subjects matching these type/interface names (short or full)" },
            path = new { type = "string", description = "Scope search to a subtree path prefix" },
            query = new { type = "string", description = "Filter by path and enrichment values (e.g. $title, $icon) ONLY — does NOT match types, interfaces, or property names. Use list_types + types parameter for capability filtering" },
            properties = new { type = "array", items = new { type = "string" }, description = "Return only these properties, e.g. [\"IsConnected\",\"BatteryLevel\"]. Implies includeProperties." },
            where = new { type = "string", description = "Filter by property values, C#-style: comparisons (== != < <= > >=) of a property against a number, true, false, null, a string or another property, combined with && (and), || (or), ! (not) and parentheses. Values compute with + - * / written with spaces around them, a leading - negates, and durations are written like 90s, 15m, 1h30m or 2d. Properties are written as paths relative to the subject, as browse returns them, with the server's path separator; a ?? b falls back to b while a is null and needs parentheses next to a comparison, &&, || or !, as in (Power ?? 0) > 100, min(a, b) and max(a, b) take the smaller or larger value, round(a) rounds to a whole number and round(a, 1) to one decimal; a bare word after a comparison is a string unless it holds the separator, is an operand of + - * /, is the operand in parentheses after the comparison or is an argument of min, max or round; a bare boolean property is a condition. Example: IsConnected == false || BatteryLevel < 0.2 || Power - Offset > Limit * 0.8. Enums compare by name, dates against ISO 8601 strings, and a date minus a date is a duration. A property the subject does not have (or that is null) is null: == null matches it, != null does not, and any other comparison with it is unknown, so neither it nor its negation matches. A property that holds subjects compares with null only." }
        }
    });

    public McpToolInfo CreateTool() => new()
    {
        Name = "search",
        Description = "Find subjects by type/interface names or by enrichments (e.g. title, path). " +
                      "IMPORTANT: query only matches path and enrichment values (e.g. $title, $icon) — NOT types, interfaces, capabilities, or property names. " +
                      "To find subjects by capability, call list_types first to get the interface name, then pass it to types. " +
                      "Use where to filter by property values and properties to return only the values you need, e.g. where='IsConnected == false' with properties=['IsConnected']. " +
                      "Use format=json for structured data, text (default) for overview.",
        InputSchema = Schema,
        Handler = HandleSearchAsync,
        Annotations = McpToolAnnotations.ReadOnly
    };

    private Task<object?> HandleSearchAsync(JsonElement input, CancellationToken cancellationToken)
    {
        var pathProvider = _configuration.ToolPathProvider;

        var registry = _rootSubjectProvider().Context.TryGetService<ISubjectRegistry>();
        if (registry is null)
        {
            return Task.FromResult<object?>(new { error = "Subject registry is not available." });
        }

        var format = input.TryGetProperty("format", out var formatElement) ? formatElement.GetString() : "text";
        var includeProperties = input.TryGetProperty("includeProperties", out var propsElement) && propsElement.GetBoolean();
        var includeAttributes = input.TryGetProperty("includeAttributes", out var attrsElement) && attrsElement.GetBoolean();
        var includeMethods = input.TryGetProperty("includeMethods", out var methodsElement) && methodsElement.GetBoolean();
        var includeInterfaces = input.TryGetProperty("includeInterfaces", out var interfacesElement) && interfacesElement.GetBoolean();

        var maxSubjects = input.TryGetProperty("maxSubjects", out var maxElement)
            ? Math.Min(maxElement.GetInt32(), _configuration.MaxSubjectsPerResponse)
            : _configuration.MaxSubjectsPerResponse;

        string[]? typeFilter = null;
        if (input.TryGetProperty("types", out var typesElement))
        {
            typeFilter = typesElement.EnumerateArray().Select(element => element.GetString()!).ToArray();
        }

        string[]? excludeTypes = null;
        if (input.TryGetProperty("excludeTypes", out var excludeElement))
        {
            excludeTypes = excludeElement.EnumerateArray().Select(e => e.GetString()!).ToArray();
        }

        var pathPrefix = input.TryGetProperty("path", out var pathPrefixElement) ? pathPrefixElement.GetString() : null;
        var query = input.TryGetProperty("query", out var queryElement) ? queryElement.GetString() : null;

        if (McpToolHelper.TryReadPropertyNames(input, out var propertyNames) is { } propertiesError)
        {
            return Task.FromResult<object?>(propertiesError);
        }

        SubjectFilterExpression? filter = null;
        if (input.TryGetProperty("where", out var whereElement) && whereElement.ValueKind != JsonValueKind.Null)
        {
            if (whereElement.ValueKind != JsonValueKind.String)
            {
                return Task.FromResult<object?>(new { error = "Parameter 'where' must be a string." });
            }

            var whereText = whereElement.GetString()!;
            if (!string.IsNullOrWhiteSpace(whereText) &&
                !SubjectFilterExpression.TryParse(whereText, pathProvider.PathSeparator, out filter, out var whereError))
            {
                return Task.FromResult<object?>(new { error = whereError });
            }
        }

        var unseenPropertyNames = UnseenPropertyNames.TryCreate(filter?.Paths, propertyNames);
        var subjects = new Dictionary<string, SubjectNode>();
        var truncated = false;
        var rootSubject = _rootSubjectProvider();
        var readability = McpSubjectReadability.For(_configuration, rootSubject);

        foreach (var (_, registered) in registry.KnownSubjects)
        {
            if (typeFilter is not null && typeFilter.Length > 0 && ShouldFilterOutByType(registered, typeFilter))
            {
                continue;
            }

            if (McpToolHelper.ShouldExcludeByType(registered, _configuration.ExcludeTypes, excludeTypes))
            {
                continue;
            }

            // Compute path cheaply before building full DTO
            var path = McpToolHelper.TryGetSubjectPath(registered, _configuration, rootSubject);
            if (path is null)
            {
                continue;
            }

            if (!string.IsNullOrEmpty(pathPrefix) &&
                !path.StartsWith(pathPrefix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!string.IsNullOrEmpty(query) && !MatchesQuery(registered, path, query))
            {
                continue;
            }

            if (!readability.IsReadableWithoutPathCheck(registered))
            {
                continue;
            }

            unseenPropertyNames?.Observe(registered, pathProvider, readability);

            if (filter is not null && !filter.Matches(registered, pathProvider, readability, _configuration.ValueTransformations))
            {
                continue;
            }

            if (subjects.Count >= maxSubjects)
            {
                truncated = true;
                break;
            }

            // Build full DTO only for subjects that pass all filters
            var node = McpToolHelper.BuildSubjectNodeDto(
                registered, path, pathProvider, _configuration,
                includeProperties, includeAttributes, includeMethods, includeInterfaces, propertyNames);

            subjects[path] = node;
        }

        var searchResult = new SearchResult
        {
            Results = subjects,
            SubjectCount = subjects.Count,
            Truncated = truncated,
            // A truncated scan stopped before seeing every subject in scope.
            Warnings = truncated ? null : unseenPropertyNames?.CreateWarnings()
        };

        if (format == "json")
        {
            return Task.FromResult<object?>(searchResult);
        }

        return Task.FromResult<object?>(McpTextFormatter.FormatSearchResult(searchResult));
    }

    private bool MatchesQuery(RegisteredSubject subject, string path, string query)
    {
        if (path.Contains(query, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        foreach (var enricher in _configuration.SubjectEnrichers)
        {
            foreach (var kvp in enricher.GetSubjectEnrichments(subject))
            {
                if (kvp.Value is string stringValue &&
                    stringValue.Contains(query, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool ShouldFilterOutByType(RegisteredSubject subject, string[] typeFilter)
    {
        var subjectType = subject.Subject.GetType();
        foreach (var filter in typeFilter)
        {
            if (subjectType.FullName == filter || subjectType.Name == filter)
            {
                return false;
            }

            if (subjectType.GetInterfaces().Any(interfaceType =>
                interfaceType.FullName == filter || interfaceType.Name == filter))
            {
                return false;
            }
        }

        return true;
    }
}
