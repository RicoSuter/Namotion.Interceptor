using System.Collections.Immutable;
using System.Text.Json;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.AI.Mcp;
using HomeBlaze.AI.Tests.Agents;
using HomeBlaze.Authorization;
using HomeBlaze.Services;
using HomeBlaze.Storage;
using HomeBlaze.Storage.Files;
using HomeBlaze.Storage.Internal;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Mcp;
using Namotion.Interceptor.Mcp.Abstractions;
using Namotion.Interceptor.Mcp.Tools;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Attributes;
using Xunit;

namespace HomeBlaze.AI.Tests.Mcp;

public sealed class HomeBlazeMarkdownSearchToolTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("homeblaze-markdown-search-");
    private readonly List<FluentStorageContainer> _storages = [];

    [Fact]
    public async Task WhenSearchingAPhrase_ThenEachMatchingPageIsReturnedWithItsLinesAndSnippets()
    {
        // Arrange
        var tool = await CreateToolAsync();

        // Act
        var result = await CallAsync(tool, new { query = "freezer" });

        // Assert
        var page = GetSinglePage(result);
        Assert.Equal("/Storage/Notes.md", page.GetProperty("path").GetString());
        Assert.Equal("Notes", page.GetProperty("title").GetString());
        Assert.Equal(2, page.GetProperty("match_count").GetInt32());
        Assert.Equal([3, 4], page.GetProperty("matches").EnumerateArray().Select(match => match.GetProperty("line").GetInt32()));
        Assert.Equal(
            ["The freezer is cold.", "The FREEZER door sticks."],
            page.GetProperty("matches").EnumerateArray().Select(match => match.GetProperty("snippet").GetString()));
        Assert.False(result.GetProperty("truncated").GetBoolean());
        Assert.Equal(3, result.GetProperty("pages_searched").GetInt32());
    }

    [Fact]
    public async Task WhenIgnoreCaseIsFalse_ThenOnlyLinesWithTheExactCaseMatch()
    {
        // Arrange
        var tool = await CreateToolAsync();

        // Act
        var result = await CallAsync(tool, new { query = "FREEZER", ignore_case = false });

        // Assert
        var page = GetSinglePage(result);
        Assert.Equal(1, page.GetProperty("match_count").GetInt32());
        Assert.Equal(4, Assert.Single(page.GetProperty("matches").EnumerateArray()).GetProperty("line").GetInt32());
    }

    [Fact]
    public async Task WhenSearchingARegularExpression_ThenThePagesWithMatchingLinesAreReturnedInPathOrder()
    {
        // Arrange
        var tool = await CreateToolAsync();

        // Act
        var result = await CallAsync(tool, new { query = @"heat\s+pump (schedule|was)", regex = true });

        // Assert
        Assert.Equal(
            ["/Storage/Docs/HeatPump.md", "/Storage/DocsArchive/Old.md"],
            result.GetProperty("pages").EnumerateArray().Select(page => page.GetProperty("path").GetString()));
    }

    [Fact]
    public async Task WhenTheRegularExpressionIsInvalid_ThenAnErrorIsReturned()
    {
        // Arrange
        var tool = await CreateToolAsync();

        // Act
        var result = await CallAsync(tool, new { query = "(", regex = true });

        // Assert
        Assert.StartsWith("Invalid regular expression:", result.GetProperty("error").GetString());
    }

    [Fact]
    public async Task WhenTheRegularExpressionBacktracksCatastrophically_ThenATimeoutErrorIsReturned()
    {
        // Arrange
        var tool = await CreateToolAsync(("Slow.md", new string('a', 40) + "!"));

        // Act
        var result = await CallAsync(tool, new { query = "^(a|aa)+$", regex = true });

        // Assert
        Assert.Equal(
            "The regular expression took longer than 100 ms on a line of '/Storage/Slow.md'; simplify it.",
            result.GetProperty("error").GetString());
    }

    [Fact]
    public async Task WhenTheQueryIsMissing_ThenAnErrorIsReturned()
    {
        // Arrange
        var tool = await CreateToolAsync();

        // Act
        var result = await CallAsync(tool, new { query = "" });

        // Assert
        Assert.Equal("Missing parameter 'query'.", result.GetProperty("error").GetString());
    }

    [Fact]
    public async Task WhenThePathIsNull_ThenAllPagesAreSearched()
    {
        // Arrange
        var tool = await CreateToolAsync();

        // Act
        var result = await CallAsync(tool, new { query = "heat pump", path = (string?)null });

        // Assert
        Assert.Equal(2, result.GetProperty("pages").GetArrayLength());
        Assert.Equal(3, result.GetProperty("pages_searched").GetInt32());
    }

    [Fact]
    public async Task WhenThePathIsNotAString_ThenAnErrorIsReturned()
    {
        // Arrange
        var tool = await CreateToolAsync();

        // Act
        var result = await CallAsync(tool, new { query = "freezer", path = 42 });

        // Assert
        Assert.Equal("Parameter 'path' must be a string.", result.GetProperty("error").GetString());
    }

    [Theory]
    [InlineData("/Storage/Docs")]
    [InlineData("Storage/Docs/")]
    [InlineData("/storage/docs")]
    public async Task WhenAPathIsGiven_ThenOnlyPagesInOrUnderItAreSearched(string path)
    {
        // Arrange
        var tool = await CreateToolAsync();

        // Act
        var result = await CallAsync(tool, new { query = "heat pump", path });

        // Assert
        var page = GetSinglePage(result);
        Assert.Equal("/Storage/Docs/HeatPump.md", page.GetProperty("path").GetString());
        Assert.Equal(1, result.GetProperty("pages_searched").GetInt32());
    }

    [Fact]
    public async Task WhenMorePagesMatchThanMaxPages_ThenTheResultIsTruncated()
    {
        // Arrange
        var tool = await CreateToolAsync();

        // Act
        var result = await CallAsync(tool, new { query = "heat pump", max_pages = 1 });

        // Assert
        var page = GetSinglePage(result);
        Assert.Equal("/Storage/Docs/HeatPump.md", page.GetProperty("path").GetString());
        Assert.True(result.GetProperty("truncated").GetBoolean());
    }

    [Fact]
    public async Task WhenMaxPagesIsZero_ThenItIsRaisedToOne()
    {
        // Arrange
        var tool = await CreateToolAsync();

        // Act
        var result = await CallAsync(tool, new { query = "heat pump", max_pages = 0 });

        // Assert
        GetSinglePage(result);
        Assert.True(result.GetProperty("truncated").GetBoolean());
    }

    [Fact]
    public async Task WhenSearchingARegularExpressionWithIgnoreCase_ThenTheCaseOfTheQueryDoesNotMatter()
    {
        // Arrange
        var tool = await CreateToolAsync();

        // Act
        var ignoringCase = await CallAsync(tool, new { query = "FREEZER door", regex = true });
        var matchingCase = await CallAsync(tool, new { query = "freezer door", regex = true, ignore_case = false });

        // Assert
        var page = GetSinglePage(ignoringCase);
        Assert.Equal("/Storage/Notes.md", page.GetProperty("path").GetString());
        Assert.Empty(matchingCase.GetProperty("pages").EnumerateArray());
    }

    [Fact]
    public async Task WhenTheTokenIsCanceled_ThenTheSearchIsCanceled()
    {
        // Arrange
        var tool = await CreateToolAsync();
        using var cancellationTokenSource = new CancellationTokenSource();
        await cancellationTokenSource.CancelAsync();

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            tool.Handler(JsonSerializer.SerializeToElement(new { query = "freezer" }), cancellationTokenSource.Token));
    }

    [Fact]
    public async Task WhenALineContainsAUnicodeLineSeparator_ThenItDoesNotStartANewLine()
    {
        // Arrange
        var tool = await CreateToolAsync(("Separator.md", "first\u2028still first line\nneedle"));

        // Act
        var result = await CallAsync(tool, new { query = "needle" });

        // Assert
        var page = GetSinglePage(result);
        Assert.Equal(2, Assert.Single(page.GetProperty("matches").EnumerateArray()).GetProperty("line").GetInt32());
    }

    [Fact]
    public async Task WhenTheLinesEndWithCarriageReturnAndLineFeed_ThenTheLineNumbersAndSnippetsAreUnaffected()
    {
        // Arrange
        var tool = await CreateToolAsync(("Windows.md", "first\r\nsecond needle\r\nthird"));

        // Act
        var result = await CallAsync(tool, new { query = "needle" });

        // Assert
        var match = Assert.Single(GetSinglePage(result).GetProperty("matches").EnumerateArray());
        Assert.Equal(2, match.GetProperty("line").GetInt32());
        Assert.Equal("second needle", match.GetProperty("snippet").GetString());
    }

    [Fact]
    public async Task WhenAPageIsEmpty_ThenItIsCountedAsSearchedButNotReturned()
    {
        // Arrange
        var tool = await CreateToolAsync(("Empty.md", ""));

        // Act
        var result = await CallAsync(tool, new { query = "freezer" });

        // Assert
        Assert.Equal(4, result.GetProperty("pages_searched").GetInt32());
        Assert.Equal("/Storage/Notes.md", GetSinglePage(result).GetProperty("path").GetString());
    }

    [Fact]
    public async Task WhenTheSnippetWindowStartsInsideASurrogatePair_ThenNoHalfPairIsReturned()
    {
        // Arrange: the match is at index 160, so the window starts at index 100, the second half of the emoji at 99.
        var tool = await CreateToolAsync(("EmojiStart.md", new string('x', 99) + "\U0001F600" + new string('x', 58) + " needle" + new string('y', 300)));

        // Act
        var result = await CallAsync(tool, new { query = "needle" });

        // Assert
        var snippet = GetSingleSnippet(result);
        Assert.Contains("needle", snippet);
        Assert.DoesNotContain('\uFFFD', snippet);
    }

    [Fact]
    public async Task WhenTheSnippetWindowEndsInsideASurrogatePair_ThenNoHalfPairIsReturned()
    {
        // Arrange: the match is at index 160, so the window ends at index 260, after the first half of the emoji at 259.
        var tool = await CreateToolAsync(("EmojiEnd.md", new string('x', 159) + " needle" + new string('y', 93) + "\U0001F600" + new string('y', 100)));

        // Act
        var result = await CallAsync(tool, new { query = "needle" });

        // Assert
        var snippet = GetSingleSnippet(result);
        Assert.Contains("needle", snippet);
        Assert.DoesNotContain('\uFFFD', snippet);
    }

    [Fact]
    public async Task WhenAPageHasMoreMatchingLinesThanTheLimit_ThenTheMatchCountIncludesAllOfThem()
    {
        // Arrange
        var tool = await CreateToolAsync(("Many.md", string.Join("\n", Enumerable.Repeat("a line with a needle", 8))));

        // Act
        var result = await CallAsync(tool, new { query = "needle" });

        // Assert
        var page = GetSinglePage(result);
        Assert.Equal(8, page.GetProperty("match_count").GetInt32());
        Assert.Equal([1, 2, 3, 4, 5], page.GetProperty("matches").EnumerateArray().Select(match => match.GetProperty("line").GetInt32()));
        Assert.False(result.GetProperty("truncated").GetBoolean());
    }

    [Fact]
    public async Task WhenAMatchIsInALongLine_ThenTheSnippetIsCutAroundIt()
    {
        // Arrange
        var tool = await CreateToolAsync(("Long.md", new string('x', 300) + " needle " + new string('y', 300)));

        // Act
        var result = await CallAsync(tool, new { query = "needle" });

        // Assert
        var snippet = GetSingleSnippet(result);
        Assert.StartsWith("…", snippet);
        Assert.EndsWith("…", snippet);
        Assert.Contains(" needle ", snippet);
        Assert.Equal(162, snippet.Length);
    }

    [Fact]
    public async Task WhenAPageHasASecretConfigurationValue_ThenTheValueIsNeitherMatchedNorShown()
    {
        // Arrange
        var device = typeof(MarkdownSearchSecretDevice).FullName;
        var tool = await CreateToolAsync(("Gateway.md", $":: {device}#gateway Host=gateway-host Password=s3cr3t\n::\n"));

        // Act
        var secretSearch = await CallAsync(tool, new { query = "s3cr3t" });
        var hostSearch = await CallAsync(tool, new { query = "gateway-host" });

        // Assert
        Assert.Empty(secretSearch.GetProperty("pages").EnumerateArray());
        var snippet = GetSingleSnippet(hostSearch);
        Assert.Contains("***", snippet);
        Assert.DoesNotContain("s3cr3t", snippet);
    }

    [Fact]
    public async Task WhenNotesOfMetadataMatch_ThenTheyAreReturnedWithThePathOfTheirSubjectAndTheirProperty()
    {
        // Arrange
        var (root, services) = await CreateGraphAsync(
        [
            ("Docs/Pump.json", """{ "speed": 1 }"""),
            ("Docs/Pump.metadata.json", """{ "notes": "Check the freezer gasket.", "$properties": { "FileSize": { "notes": "Grows with the freezer log." } } }""")
        ]);
        var tools = CreateTools(services, root, isAgent: true);

        // Act
        var result = await CallAsync(tools[HomeBlazeMarkdownSearchToolProvider.SearchMarkdownToolName], new { query = "freezer" });

        // Assert
        var matches = result.GetProperty("pages").EnumerateArray().ToArray();
        Assert.Equal(
            ["/Storage/Docs/Pump.json", "/Storage/Docs/Pump.json", "/Storage/Notes.md"],
            matches.Select(match => match.GetProperty("path").GetString()));
        Assert.Equal(
            [null, "FileSize", null],
            matches.Select(match => match.TryGetProperty("property", out var property) ? property.GetString() : null));
        Assert.Equal(["notes", "notes"], matches.Take(2).Select(match => match.GetProperty("kind").GetString()));
        Assert.False(matches[2].TryGetProperty("kind", out _));
        Assert.Equal("Check the freezer gasket.", matches[0].GetProperty("matches")[0].GetProperty("snippet").GetString());
        Assert.Equal(1, matches[1].GetProperty("matches")[0].GetProperty("line").GetInt32());
        Assert.Equal(
            ["/Storage/Docs/Pump.json/HomeBlaze:Metadata", "/Storage/Docs/Pump.json/FileSize@HomeBlaze:Metadata"],
            matches.Take(2).Select(match => match.GetProperty("read").GetString()));
        Assert.False(matches[2].TryGetProperty("read", out _));
        var subjectNotes = await CallAsync(tools["get_property"], new { path = matches[0].GetProperty("read").GetString() });
        var propertyNotes = await CallAsync(tools["get_property"], new { path = matches[1].GetProperty("read").GetString() });
        Assert.Equal("Check the freezer gasket.", subjectNotes.GetProperty("value").GetProperty("notes").GetString());
        Assert.Equal("Grows with the freezer log.", propertyNotes.GetProperty("value").GetProperty("notes").GetString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenNotesBelongToAConfigurationProperty_ThenTheyAreNotSearched(bool isAgent)
    {
        // Arrange
        var (root, services) = await CreateGraphAsync(
        [
            ("Docs/Gateway.json", $$"""{ "$type": "{{typeof(MarkdownSearchSecretDevice).FullName}}" }"""),
            ("Docs/Gateway.metadata.json", """{ "notes": "The freezer gateway.", "$properties": { "Host": { "notes": "The freezer host." } } }""")
        ]);
        var tool = CreateTool(services, root, isAgent);

        // Act
        var result = await CallAsync(tool, new { query = "freezer" });

        // Assert
        var matches = result.GetProperty("pages").EnumerateArray().ToArray();
        Assert.Equal(
            ["/Storage/Docs/Gateway", "/Storage/Notes.md"],
            matches.Select(match => match.GetProperty("path").GetString()));
        Assert.All(matches, match => Assert.False(match.TryGetProperty("property", out _)));
    }

    [Fact]
    public async Task WhenThePathIsGiven_ThenOnlyNotesInOrUnderItAreSearched()
    {
        // Arrange
        var tool = await CreateToolAsync(
            ("Docs/Pump.json", """{ "speed": 1 }"""),
            ("Docs/Pump.metadata.json", """{ "notes": "Check the heat pump filter." }"""));

        // Act
        var result = await CallAsync(tool, new { query = "heat pump", path = "/Storage/Docs" });

        // Assert
        Assert.Equal(
            ["/Storage/Docs/HeatPump.md", "/Storage/Docs/Pump.json"],
            result.GetProperty("pages").EnumerateArray().Select(page => page.GetProperty("path").GetString()));
    }

    [Fact]
    public async Task WhenNotesBelongToASubjectOfATypeThatIsNotBrowsable_ThenTheyAreNotSearched()
    {
        // Arrange
        var tool = await CreateToolAsync(
            ("Docs/Hidden.json", $$"""{ "$type": "{{typeof(NonBrowsableDevice).FullName}}" }"""),
            ("Docs/Hidden.metadata.json", """{ "notes": "The freezer key hangs here." }"""));

        // Act
        var result = await CallAsync(tool, new { query = "freezer" });

        // Assert
        Assert.Equal(["/Storage/Notes.md"], result.GetProperty("pages").EnumerateArray().Select(page => page.GetProperty("path").GetString()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenNotesBelongToAnAgent_ThenNoClientSearchesThem(bool isAgent)
    {
        // Arrange
        var (root, services) = await CreateGraphAsync([]);
        var agent = AgentTestContext.CreateAgent(AgentTestContext.CreateServices(root));
        root.Children = new Dictionary<string, IInterceptorSubject>(root.Children) { ["Agent"] = agent };
        var metadata = ImmutableDictionary<string, JsonElement>.Empty.Add("notes", JsonElement.Parse("\"The freezer list of the agent.\""));
        agent.TryGetRegisteredSubject()!.AddProperty(KnownAttributes.Metadata, metadata.GetType(), _ => metadata, null);
        var tool = CreateTool(services, root, isAgent);

        // Act
        var result = await CallAsync(tool, new { query = "freezer" });

        // Assert
        Assert.Equal(["/Storage/Notes.md"], result.GetProperty("pages").EnumerateArray().Select(page => page.GetProperty("path").GetString()));
    }

    [Fact]
    public async Task WhenARoleDeniesExecuteOnReadRawContentOfAPage_ThenThePageIsNotSearched()
    {
        // Arrange
        var role = new AuthorizationRole
        {
            Name = "NoNotesPage",
            Includes = [BuiltInRoles.ReaderName],
            Deny = [new PermissionRule { Paths = ["Storage/Notes.md/ReadRawContent"], Actions = [AuthorizationActions.Execute] }]
        };
        var (root, services) = await CreateGraphAsync([]);
        var accessPolicy = TestAccessPolicies.Create(role.Name, root, role);
        var tool = CreateTools(services, root, accessPolicy)[HomeBlazeMarkdownSearchToolProvider.SearchMarkdownToolName];

        // Act
        var result = await CallAsync(tool, new { query = "# " });

        // Assert
        Assert.Equal(
            ["/Storage/Docs/HeatPump.md", "/Storage/DocsArchive/Old.md"],
            result.GetProperty("pages").EnumerateArray().Select(page => page.GetProperty("path").GetString()));
        Assert.Equal(2, result.GetProperty("pages_searched").GetInt32());
    }

    [Fact]
    public async Task WhenARoleHidesAFolder_ThenItsPagesAreNotSearched()
    {
        // Arrange
        var role = new AuthorizationRole
        {
            Name = "NoDocs",
            Includes = [BuiltInRoles.ReaderName],
            Deny = [new PermissionRule { Paths = ["Storage/Docs/**"], Actions = [PermissionAction.Read] }]
        };
        var (root, services) = await CreateGraphAsync([]);
        var tool = CreateTools(services, root, TestAccessPolicies.Create(role.Name, root, role))[HomeBlazeMarkdownSearchToolProvider.SearchMarkdownToolName];

        // Act
        var result = await CallAsync(tool, new { query = "heat pump" });

        // Assert
        Assert.Equal(["/Storage/DocsArchive/Old.md"], result.GetProperty("pages").EnumerateArray().Select(page => page.GetProperty("path").GetString()));
    }

    [Fact]
    public async Task WhenARoleDeniesReadOnMetadata_ThenNotesAreNotSearched()
    {
        // Arrange
        var role = new AuthorizationRole
        {
            Name = "NoMetadata",
            Includes = [BuiltInRoles.ReaderName],
            Deny = [new PermissionRule { Tags = [MemberTags.Metadata], Actions = [PermissionAction.Read] }]
        };
        var (root, services) = await CreateGraphAsync(
        [
            ("Docs/Pump.json", """{ "speed": 1 }"""),
            ("Docs/Pump.metadata.json", """{ "notes": "Check the freezer gasket.", "$properties": { "FileSize": { "notes": "Grows with the freezer log." } } }""")
        ]);
        var tool = CreateTools(services, root, TestAccessPolicies.Create(role.Name, root, role))[HomeBlazeMarkdownSearchToolProvider.SearchMarkdownToolName];

        // Act
        var result = await CallAsync(tool, new { query = "freezer" });

        // Assert
        Assert.Equal(["/Storage/Notes.md"], result.GetProperty("pages").EnumerateArray().Select(page => page.GetProperty("path").GetString()));
    }

    [Fact]
    public async Task WhenARoleHidesTheMetadataOfAFolder_ThenItsNotesAreNotSearched()
    {
        // Arrange
        var role = new AuthorizationRole
        {
            Name = "NoFolderMetadata",
            Includes = [BuiltInRoles.ReaderName],
            Deny = [new PermissionRule { Paths = ["Storage/Docs/*"], Tags = [MemberTags.Metadata], Actions = [PermissionAction.Read] }]
        };
        var (root, services) = await CreateGraphAsync([("Docs/.metadata.json", """{ "notes": "The folder gasket." }""")]);
        var tool = CreateTools(services, root, TestAccessPolicies.Create(role.Name, root, role))[HomeBlazeMarkdownSearchToolProvider.SearchMarkdownToolName];

        // Act
        var result = await CallAsync(tool, new { query = "gasket" });

        // Assert
        Assert.Empty(result.GetProperty("pages").EnumerateArray());
    }

    [Fact]
    public async Task WhenARoleHidesAPropertyThatShadowsADictionaryKey_ThenThePathUsesTheShortKeyAndOnlyTheReadableNotesAreFound()
    {
        // Arrange
        var (root, services) = await CreateGraphAsync([]);
        var hidden = new MarkdownSearchSecretDevice();
        var readable = new MarkdownSearchSecretDevice();
        var house = new SegmentCollisionFolder
        {
            Kitchen = hidden,
            Children = new Dictionary<string, IInterceptorSubject> { ["Kitchen"] = readable }
        };
        root.Children = new Dictionary<string, IInterceptorSubject>(root.Children) { ["House"] = house };
        AddNotes(hidden, "The hidden gasket.");
        AddNotes(readable, "The readable gasket.");

        // Hiding the property leaves the hidden device without a readable path and the key it shadowed without a collision.
        var role = new AuthorizationRole
        {
            Name = "NoKitchenProperty",
            Includes = [BuiltInRoles.ReaderName],
            Deny = [new PermissionRule { Paths = ["House/Kitchen"], Actions = [PermissionAction.Read] }]
        };
        var tools = CreateTools(services, root, TestAccessPolicies.Create(role.Name, root, role));

        // Act
        var result = await CallAsync(tools[HomeBlazeMarkdownSearchToolProvider.SearchMarkdownToolName], new { query = "gasket" });
        var search = await CallAsync(tools["search"], new { format = "json", types = new[] { nameof(MarkdownSearchSecretDevice) } });

        // Assert
        var page = GetSinglePage(result);
        // As search builds it: the hidden property is treated as absent, so the key needs no explicit form.
        Assert.Equal("/House/Kitchen", page.GetProperty("path").GetString());
        Assert.Equal("The readable gasket.", page.GetProperty("matches")[0].GetProperty("snippet").GetString());
        Assert.Equal(["/House/Kitchen"], search.GetProperty("results").EnumerateObject().Select(entry => entry.Name));
    }

    [Fact]
    public async Task WhenAPageHasNotes_ThenThePageComesBeforeItsNotes()
    {
        // Arrange
        var (root, services) = await CreateGraphAsync([]);
        var page = ((FluentStorageContainer)root.Children["Storage"]).Children["Notes.md"];
        var metadata = ImmutableDictionary<string, JsonElement>.Empty.Add("notes", JsonElement.Parse("\"The freezer page.\""));
        page.TryGetRegisteredSubject()!.AddProperty(KnownAttributes.Metadata, metadata.GetType(), _ => metadata, null);
        var tool = CreateTool(services, root, isAgent: true);

        // Act
        var result = await CallAsync(tool, new { query = "freezer" });

        // Assert
        var matches = result.GetProperty("pages").EnumerateArray().ToArray();
        Assert.Equal(["/Storage/Notes.md", "/Storage/Notes.md"], matches.Select(match => match.GetProperty("path").GetString()));
        Assert.Equal([false, true], matches.Select(match => match.TryGetProperty("kind", out _)));
    }

    [Fact]
    public async Task WhenARoleDeniesReadOnTheTitleOfAPage_ThenThePageAndItsNotesAreFoundWithoutTheTitle()
    {
        // Arrange
        var role = new AuthorizationRole
        {
            Name = "NoNotesTitle",
            Includes = [BuiltInRoles.ReaderName],
            Deny = [new PermissionRule { Paths = ["Storage/Notes.md/Title"], Actions = [PermissionAction.Read] }]
        };
        var (root, services) = await CreateGraphAsync([]);
        AddNotes(((FluentStorageContainer)root.Children["Storage"]).Children["Notes.md"], "The freezer page.");
        var readerTool = CreateTools(services, root, TestAccessPolicies.Create(BuiltInRoles.ReaderName, root))[HomeBlazeMarkdownSearchToolProvider.SearchMarkdownToolName];
        var tool = CreateTools(services, root, TestAccessPolicies.Create(role.Name, root, role))[HomeBlazeMarkdownSearchToolProvider.SearchMarkdownToolName];

        // Act
        var readerResult = await CallAsync(readerTool, new { query = "freezer" });
        var result = await CallAsync(tool, new { query = "freezer" });

        // Assert
        Assert.Equal(["Notes", "Notes"], readerResult.GetProperty("pages").EnumerateArray().Select(GetTitle));
        var matches = result.GetProperty("pages").EnumerateArray().ToArray();
        Assert.Equal([false, true], matches.Select(match => match.TryGetProperty("kind", out _)));
        Assert.Equal([null, null], matches.Select(GetTitle));
    }

    [Fact]
    public async Task WhenTheRootHasNotes_ThenTheyAreFoundAtTheRootWithThePathToReadThem()
    {
        // Arrange
        var (root, services) = await CreateGraphAsync([]);
        var metadata = ImmutableDictionary<string, JsonElement>.Empty.Add("notes", JsonElement.Parse("\"The freezer of the house.\""));
        root.TryGetRegisteredSubject()!.AddProperty(KnownAttributes.Metadata, metadata.GetType(), _ => metadata, null);
        var tool = CreateTool(services, root, isAgent: true);

        // Act
        var result = await CallAsync(tool, new { query = "house" });

        // Assert
        var page = GetSinglePage(result);
        Assert.Equal("/", page.GetProperty("path").GetString());
        Assert.Equal("/HomeBlaze:Metadata", page.GetProperty("read").GetString());
    }

    [Fact]
    public async Task WhenTheConfigurationIsReadOnly_ThenSearchMarkdownIsOfferedAsAReadOnlyTool()
    {
        // Act
        var tool = await CreateToolAsync();

        // Assert
        Assert.Same(McpToolAnnotations.ReadOnly, tool.Annotations);
    }

    [Fact]
    public async Task WhenAPagesFirstParentIsOutsideTheToolRoot_ThenItsPathGoesThroughTheParentInsideIt()
    {
        // Arrange
        // The page got the storage first, which the tool root below does not hold.
        var (graphRoot, services) = await CreateGraphAsync([]);
        var page = ((IInterceptorSubject)graphRoot).Context.GetService<ISubjectRegistry>().KnownSubjects.Values
            .Select(subject => subject.Subject)
            .OfType<MarkdownFile>()
            .Single(file => file.Name == "Notes.md");
        var toolRoot = new AgentTestRoot(((IInterceptorSubject)graphRoot).Context)
        {
            Children = new Dictionary<string, IInterceptorSubject> { ["Page"] = page }
        };
        var tool = CreateTool(services, toolRoot, isAgent: false);

        // Act
        var result = await CallAsync(tool, new { query = "freezer" });

        // Assert
        Assert.Equal(["/Page"], result.GetProperty("pages").EnumerateArray().Select(match => match.GetProperty("path").GetString()));
    }

    [Fact]
    public async Task WhenARoleHidesThePropertyHoldingAPageThroughItsFirstParent_ThenItsPathGoesThroughTheReadableParent()
    {
        // Arrange
        // The page got the storage first, whose children the role hides.
        var (root, services) = await CreateGraphAsync([]);
        var page = ((FluentStorageContainer)root.Children["Storage"]).Children["Notes.md"];
        root.Children = new Dictionary<string, IInterceptorSubject>(root.Children) { ["Page"] = page };
        var role = new AuthorizationRole
        {
            Name = "NoStorageChildren",
            Includes = [BuiltInRoles.ReaderName],
            Deny = [new PermissionRule { Types = [typeof(FluentStorageContainer).FullName!], Paths = ["**/" + nameof(FluentStorageContainer.Children)], Actions = [PermissionAction.Read] }]
        };
        var tool = CreateTools(services, root, TestAccessPolicies.Create(role.Name, root, role))[HomeBlazeMarkdownSearchToolProvider.SearchMarkdownToolName];

        // Act
        var result = await CallAsync(tool, new { query = "freezer" });

        // Assert
        Assert.Equal(["/Page"], result.GetProperty("pages").EnumerateArray().Select(match => match.GetProperty("path").GetString()));
    }

    private async Task<McpToolInfo> CreateToolAsync(params (string Path, string Content)[] additionalFiles)
    {
        var (root, services) = await CreateGraphAsync(additionalFiles);
        return CreateTool(services, root, isAgent: true);
    }

    private static McpToolInfo CreateTool(IServiceProvider services, AgentTestRoot root, bool isAgent) =>
        CreateTools(services, root, isAgent)[HomeBlazeMarkdownSearchToolProvider.SearchMarkdownToolName];

    // The tools of an agent holding operator, or of a client allowed everything the system rules leave.
    private static Dictionary<string, McpToolInfo> CreateTools(IServiceProvider services, AgentTestRoot root, bool isAgent) =>
        CreateTools(services, root, isAgent ? TestAccessPolicies.Operator(root) : TestAccessPolicies.AllowAll(root));

    private static Dictionary<string, McpToolInfo> CreateTools(IServiceProvider services, AgentTestRoot root, IMcpAccessPolicy accessPolicy)
    {
        var configuration = HomeBlazeMcpConfigurationFactory.Create(services, () => root, isReadOnly: true, accessPolicy);
        return new McpToolFactory(root, configuration).CreateTools().ToDictionary(tool => tool.Name);
    }

    private async Task<(AgentTestRoot Root, IServiceProvider Services)> CreateGraphAsync((string Path, string Content)[] additionalFiles)
    {
        WriteFile("Notes.md", "# Notes\n\nThe freezer is cold.\nThe FREEZER door sticks.");
        WriteFile("Docs/HeatPump.md", "# Heat pump\n\nThe heat pump schedule starts at 06:00.");
        WriteFile("DocsArchive/Old.md", "# Old\n\nThe heat pump was replaced.");
        foreach (var (path, content) in additionalFiles)
        {
            WriteFile(path, content);
        }

        var typeProvider = new TypeProvider();
        typeProvider.AddAssembly(typeof(FluentStorageContainer).Assembly);
        typeProvider.AddAssembly(typeof(MarkdownSearchSecretDevice).Assembly);
        var typeRegistry = new SubjectTypeRegistry(typeProvider);

        var services = new ServiceCollection();
        var context = SubjectContextFactory.Create(services);
        services.AddSingleton(typeProvider);
        services.AddSingleton(typeRegistry);
        services.AddSingleton(context);
        services.AddSingleton<SubjectFactory>();
        services.AddSingleton<ConfigurableSubjectSerializer>();
        AgentTestRoot? root = null;
        services.AddSingleton(new SubjectPathResolver(context, () => root));
        services.AddSingleton<MarkdownContentParser>();
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        var serviceProvider = services.BuildServiceProvider();

        var storage = new FluentStorageContainer(typeRegistry, serviceProvider.GetRequiredService<ConfigurableSubjectSerializer>(), serviceProvider)
        {
            ConnectionString = _directory.FullName,
            EnableFileWatching = false
        };
        _storages.Add(storage);

        root = new AgentTestRoot(context) { Children = new Dictionary<string, IInterceptorSubject> { ["Storage"] = storage } };
        await storage.ConnectAsync(CancellationToken.None);
        return (root, serviceProvider);
    }

    private static void AddNotes(IInterceptorSubject subject, string notes)
    {
        var metadata = ImmutableDictionary<string, JsonElement>.Empty.Add("notes", JsonSerializer.SerializeToElement(notes));
        subject.TryGetRegisteredSubject()!.AddProperty(KnownAttributes.Metadata, metadata.GetType(), _ => metadata, null);
    }

    private static JsonElement GetSinglePage(JsonElement result) =>
        Assert.Single(result.GetProperty("pages").EnumerateArray());

    private static string? GetTitle(JsonElement match) =>
        match.TryGetProperty("title", out var title) ? title.GetString() : null;

    private static string GetSingleSnippet(JsonElement result) =>
        Assert.Single(GetSinglePage(result).GetProperty("matches").EnumerateArray())
            .GetProperty("snippet").GetString()!;

    private static async Task<JsonElement> CallAsync(McpToolInfo tool, object input) =>
        JsonSerializer.SerializeToElement(await tool.Handler(JsonSerializer.SerializeToElement(input), CancellationToken.None));

    private void WriteFile(string relativePath, string content)
    {
        var fullPath = Path.Combine(_directory.FullName, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, content);
    }

    public void Dispose()
    {
        foreach (var storage in _storages)
        {
            storage.Dispose();
        }

        _directory.Delete(recursive: true);
    }
}

[InterceptorSubject]
public partial class MarkdownSearchSecretDevice : IConfigurable
{
    [Configuration]
    public partial string? Host { get; set; }

    [Configuration(IsSecret = true)]
    public partial string? Password { get; set; }

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>
/// A folder whose property and dictionary key share the segment Kitchen, so the tools build the path of the key with its
/// explicit form while the property is readable, and with its short form when an access policy hides the property.
/// </summary>
[InterceptorSubject]
public partial class SegmentCollisionFolder
{
    public SegmentCollisionFolder()
    {
        Children = new Dictionary<string, IInterceptorSubject>();
    }

    public partial IInterceptorSubject? Kitchen { get; set; }

    [InlinePaths]
    public partial Dictionary<string, IInterceptorSubject> Children { get; set; }
}
