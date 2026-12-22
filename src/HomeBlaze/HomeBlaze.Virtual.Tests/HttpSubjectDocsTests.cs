using System.Text.Json;
using System.Text.RegularExpressions;
using HomeBlaze.Virtual.Json;
using HomeBlaze.Virtual.Model;

namespace HomeBlaze.Virtual.Tests;

public partial class HttpSubjectDocsTests
{
    private const string PagePath = "src/HomeBlaze/HomeBlaze/Data/Files/Docs/administration/http-subjects.md";

    [Fact]
    public void WhenTheDocsShowAQuery_ThenItParses()
    {
        // Arrange
        var page = File.ReadAllText(Path.Combine(FindRepositoryRoot(), PagePath)).Replace("\r\n", "\n");

        // Act
        var exampleQueries = JsonBlock().Matches(page).SelectMany(block => ReadEntries(block.Groups["json"].Value)).ToList();
        var recipeQueries = RecipeRow().Matches(page)
            .Select(row => (Query: row.Groups["query"].Value, Aggregate: ParseAggregate(row.Groups["aggregate"].Value)))
            .ToList();

        // Assert
        Assert.NotEmpty(exampleQueries);
        Assert.Equal(7, recipeQueries.Count);
        Assert.All(exampleQueries.Concat(recipeQueries), entry =>
        {
            var isParsed = JsonQuery.TryParse(entry.Query, entry.Aggregate, out _, out var error);
            Assert.True(isParsed, $"{entry.Query}: {error}");
        });
    }

    private static List<(string Query, VirtualAggregate? Aggregate)> ReadEntries(string json)
    {
        using var document = JsonDocument.Parse(json);
        var entries = new List<(string, VirtualAggregate?)>();
        Collect(document.RootElement, entries);
        return entries;
    }

    private static void Collect(JsonElement element, List<(string, VirtualAggregate?)> entries)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        if (element.TryGetProperty("json", out var query))
        {
            var aggregate = element.TryGetProperty("aggregate", out var name) ? ParseAggregate(name.GetString()!) : null;
            entries.Add((query.GetString()!, aggregate));
        }

        foreach (var property in element.EnumerateObject())
        {
            Collect(property.Value, entries);
        }
    }

    private static VirtualAggregate? ParseAggregate(string name) =>
        name.Length == 0 ? null : Enum.Parse<VirtualAggregate>(name);

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "src", "Namotion.Interceptor.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    [GeneratedRegex("^```json\n(?<json>.*?)\n```$", RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex JsonBlock();

    // A row of the recipe table: the wish, a query that starts at the root, and the aggregate, which may be empty.
    [GeneratedRegex(@"^\|[^|\n]*\| `(?<query>\$[^`]*)` \|(?: `(?<aggregate>\w+)`)? *\|", RegexOptions.Multiline)]
    private static partial Regex RecipeRow();
}
