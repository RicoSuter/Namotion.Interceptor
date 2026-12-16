using System.Text.Json;
using HomeBlaze.Abstractions.Metadata;
using HomeBlaze.AI.Agents;
using HomeBlaze.AI.Mcp;
using HomeBlaze.AI.Tests.Agents;
using HomeBlaze.Components;
using HomeBlaze.Authorization;
using HomeBlaze.Services;
using HomeBlaze.Storage;
using HomeBlaze.Storage.Files;
using HomeBlaze.Storage.Internal;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Mcp;
using Namotion.Interceptor.Mcp.Abstractions;
using Namotion.Interceptor.Mcp.Tools;
using Namotion.Interceptor.Registry;
using Xunit;

namespace HomeBlaze.AI.Tests.Mcp;

public sealed class HomeBlazeMarkdownToolTests : IDisposable
{
    private const string NotesPath = "/Storage/Notes.md";
    private const string DocsPath = "/Storage/Docs";

    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("homeblaze-markdown-tools-");
    private readonly List<FluentStorageContainer> _storages = [];
    private readonly List<ServiceProvider> _serviceProviders = [];

    [Fact]
    public async Task WhenEditingAMarkdownFile_ThenTheUniquePassageIsReplaced()
    {
        // Arrange
        var (root, storage, services) = await CreateGraphAsync();
        var tools = CreateTools(services, root);

        // Act
        var result = await CallAsync(tools["edit_markdown"], new { path = NotesPath, old_text = "cold", new_text = "too warm" });

        // Assert
        Assert.True(result.GetProperty("success").GetBoolean());
        Assert.Equal("# Notes\n\nThe freezer is too warm.", ReadFile("Notes.md"));
        Assert.Equal("# Notes\n\nThe freezer is too warm.", GetNotes(storage).Content);
    }

    [Fact]
    public async Task WhenWritingAMarkdownFile_ThenItsWholeContentIsReplaced()
    {
        // Arrange
        var (root, storage, services) = await CreateGraphAsync();
        var tools = CreateTools(services, root);

        // Act
        var result = await CallAsync(tools["write_markdown"], new { path = NotesPath, content = "# Rewritten" });

        // Assert
        Assert.True(result.GetProperty("success").GetBoolean());
        Assert.Equal("# Rewritten", ReadFile("Notes.md"));
        Assert.Equal("# Rewritten", GetNotes(storage).Content);
    }

    [Theory]
    [InlineData("edit_markdown")]
    [InlineData("write_markdown")]
    public async Task WhenAnAgentIsAnOperator_ThenThePageWritingToolsChangeThePage(string toolName)
    {
        // Arrange
        var (root, storage, services) = await CreateGraphAsync();
        var tools = CreateTools(services, root, accessPolicy: TestAccessPolicies.Operator(root));
        var expected = toolName == "edit_markdown" ? "# Notes\n\nThe freezer is too warm." : "# Rewritten";
        object input = toolName == "edit_markdown"
            ? new { path = NotesPath, old_text = "cold", new_text = "too warm" }
            : new { path = NotesPath, content = "# Rewritten" };

        // Act
        var result = await CallAsync(tools[toolName], input);

        // Assert
        Assert.True(result.GetProperty("success").GetBoolean(), result.ToString());
        Assert.Equal(expected, ReadFile("Notes.md"));
        Assert.Equal(expected, GetNotes(storage).Content);
    }

    [Fact]
    public async Task WhenAnOperatorRunsReplaceContentThroughInvokeOperation_ThenThePageIsChanged()
    {
        // Arrange
        var (root, storage, services) = await CreateGraphAsync();
        var tools = CreateTools(services, root, accessPolicy: TestAccessPolicies.Operator(root));

        // Act
        var result = await CallAsync(tools["invoke_operation"], new
        {
            path = NotesPath, method = "ReplaceContent", parameters = new { content = "# Rewritten" }
        });

        // Assert
        Assert.True(result.GetProperty("success").GetBoolean(), result.ToString());
        Assert.Equal("# Rewritten", ReadFile("Notes.md"));
        Assert.Equal("# Rewritten", GetNotes(storage).Content);
    }

    [Theory]
    [InlineData("edit_markdown", "cold")]
    [InlineData("edit_markdown", "missing")]
    [InlineData("write_markdown", null)]
    [InlineData("invoke_operation", null)]
    public async Task WhenTheRolesDenyReadingTheContentOfAPage_ThenThePageToolsAreRefusedWithoutRevealingItsText(string toolName, string? oldText)
    {
        // Arrange
        var (root, storage, services) = await CreateGraphAsync();
        var noPageText = new AuthorizationRole
        {
            Name = "no-page-text",
            Includes = [BuiltInRoles.OperatorName],
            Deny = [new PermissionRule { Paths = ["**/" + nameof(MarkdownFile.Content)], Actions = [PermissionAction.Read] }]
        };
        var tools = CreateTools(services, root, accessPolicy: TestAccessPolicies.Create(noPageText.Name, root, noPageText));
        object input = toolName switch
        {
            "edit_markdown" => new { path = NotesPath, old_text = oldText, new_text = "too warm" },
            "write_markdown" => new { path = NotesPath, content = "# Rewritten" },
            _ => new { path = NotesPath, method = "ReplaceText", parameters = new { oldText = "cold", newText = "too warm" } }
        };

        // Act
        var result = await CallAsync(tools[toolName], input);

        // Assert
        Assert.Equal("This page is not editable. The access policy does not allow it.", result.GetProperty("error").GetString());
        Assert.Equal("# Notes\n\nThe freezer is cold.", ReadFile("Notes.md"));
        Assert.Equal("# Notes\n\nThe freezer is cold.", GetNotes(storage).Content);
    }

    [Fact]
    public async Task WhenTheRolesDenyReadingThePage_ThenTheToolsDoNotFindIt()
    {
        // Arrange
        var (root, storage, services) = await CreateGraphAsync();
        var noNotes = new AuthorizationRole
        {
            Name = "no-notes",
            Includes = [BuiltInRoles.OperatorName],
            Deny = [new PermissionRule { Paths = ["Storage/Notes.md/**"], Actions = [PermissionAction.Read] }]
        };
        var tools = CreateTools(services, root, accessPolicy: TestAccessPolicies.Create(noNotes.Name, root, noNotes));

        // Act
        var result = await CallAsync(tools["edit_markdown"], new { path = NotesPath, old_text = "cold", new_text = "too warm" });

        // Assert
        Assert.Equal("Subject not found.", result.GetProperty("error").GetString());
        Assert.Equal("# Notes\n\nThe freezer is cold.", GetNotes(storage).Content);
    }

    [Fact]
    public async Task WhenAnOperationOfAPageRuns_ThenOnlyTheContentOfThatPageIsReadAsTheRolesAllowAndOtherMembersTheToolsDoNotListStayHidden()
    {
        // Arrange
        var (root, storage, services) = await CreateGraphAsync();
        var configuration = HomeBlazeMcpConfigurationFactory.Create(services, () => root, TestAccessPolicies.Operator(root));
        var notes = GetNotes(storage).TryGetRegisteredSubject()!;
        var readme = Assert.IsType<MarkdownFile>(Assert.IsType<VirtualFolder>(storage.Children["Docs"]).Children["Readme.md"]).TryGetRegisteredSubject()!;

        // Act
        var permissions = McpPageReadAccess.Create(configuration).CreatePermissions(
            root, forOperation: true, notes.TryGetProperty(HomeBlazeMarkdownToolProvider.ReplaceTextMethodName));

        // Assert
        Assert.True(permissions.CanRead(notes.TryGetProperty(nameof(MarkdownFile.Content))!));
        Assert.False(permissions.CanRead(readme.TryGetProperty(nameof(MarkdownFile.Content))!));
        Assert.False(permissions.CanRead(notes.TryGetProperty(nameof(MarkdownFile.Frontmatter))!));
        Assert.True(permissions.CanInvoke(notes.TryGetProperty(HomeBlazeMarkdownToolProvider.ReplaceTextMethodName)!));
        Assert.False(permissions.CanInvoke(notes.TryGetProperty(HomeBlazeMarkdownToolProvider.ReplaceContentMethodName)!));
    }

    [Theory]
    [InlineData(BuiltInRoles.ReaderName, HomeBlazeMarkdownToolProvider.ReplaceContentMethodName)]
    [InlineData(BuiltInRoles.ReaderName, HomeBlazeMarkdownToolProvider.ReplaceTextMethodName)]
    [InlineData(BuiltInRoles.OperatorName, HomeBlazeMarkdownToolProvider.ReplaceContentMethodName)]
    [InlineData(BuiltInRoles.OperatorName, HomeBlazeMarkdownToolProvider.ReplaceTextMethodName)]
    public async Task WhenTheServerHoldsReaderOrOperator_ThenOnlyOperatorRewritesAPage(string roleName, string methodName)
    {
        // Arrange
        var (root, storage, services) = await CreateGraphAsync();
        var configuration = HomeBlazeMcpConfigurationFactory.Create(services, () => root, TestAccessPolicies.Create(roleName, root));
        var invoker = new McpMethodInvoker(() => root, configuration, services, NullLogger.Instance);
        var arguments = methodName == HomeBlazeMarkdownToolProvider.ReplaceContentMethodName
            ? JsonSerializer.SerializeToElement(new { content = "# Rewritten" })
            : JsonSerializer.SerializeToElement(new { oldText = "# Notes\n\nThe freezer is cold.", newText = "# Rewritten" });

        // Act
        var result = JsonSerializer.SerializeToElement(await invoker.InvokeAsync(
            GetNotes(storage).TryGetRegisteredSubject()!, methodName, MethodKind.Operation, arguments, CancellationToken.None));

        // Assert
        if (roleName == BuiltInRoles.ReaderName)
        {
            Assert.True(result.TryGetProperty("error", out _));
            Assert.Equal("# Notes\n\nThe freezer is cold.", GetNotes(storage).Content);
        }
        else
        {
            Assert.True(result.GetProperty("success").GetBoolean());
            Assert.Equal("# Rewritten", GetNotes(storage).Content);
        }
    }

    [Theory]
    [InlineData("/Storage/Docs/Readme.md", "Docs/Readme.md", true)]
    [InlineData(NotesPath, "Notes.md", false)]
    public async Task WhenACustomRoleRunsReplaceContentOnlyBelowDocs_ThenOnlyPagesThereAreWritten(string path, string file, bool isAllowed)
    {
        // Arrange
        var (root, _, services) = await CreateGraphAsync();
        var docsEditor = new AuthorizationRole
        {
            Name = "docs-editor",
            Includes = [BuiltInRoles.ReaderName],
            Allow = [new PermissionRule { Paths = ["Storage/Docs/**/ReplaceContent"], Actions = [AuthorizationActions.Execute] }]
        };
        var tools = CreateTools(services, root, accessPolicy: TestAccessPolicies.Create(docsEditor.Name, root, docsEditor));
        var before = ReadFile(file);

        // Act
        var result = await CallAsync(tools["write_markdown"], new { path, content = "# Rewritten" });

        // Assert
        Assert.Equal(isAllowed, result.TryGetProperty("success", out _));
        Assert.Equal(isAllowed ? "# Rewritten" : before, ReadFile(file));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenAnAgentAddsAWidgetOfASubject_ThenOnlyASubjectItIsShownIsAccepted(bool hidesDocs)
    {
        // Arrange
        var (root, storage, services) = await CreateGraphAsync();
        var docsHidden = new AuthorizationRole
        {
            Name = "docs-hidden",
            Includes = [BuiltInRoles.OperatorName],
            Deny = [new PermissionRule { Paths = ["Storage/Docs/**"], Actions = [PermissionAction.Read] }]
        };
        var tools = CreateTools(services, root, accessPolicy: hidesDocs ? TestAccessPolicies.Create(docsHidden.Name, root, docsHidden) : null);
        var content = "# Notes\n\nThe freezer is cold.\n\n:: HomeBlaze.Components.Widget Path=/Storage/Docs/Readme.md\n::";

        // Act
        var result = await CallAsync(tools["write_markdown"], new { path = NotesPath, content });

        // Assert
        if (hidesDocs)
        {
            Assert.Contains("leads to no existing subject", result.GetProperty("error").GetString());
            Assert.Equal("# Notes\n\nThe freezer is cold.", GetNotes(storage).Content);
        }
        else
        {
            Assert.True(result.GetProperty("success").GetBoolean());
            Assert.Equal(content, ReadFile("Notes.md"));
        }
    }

    [Theory]
    [InlineData("edit_markdown", "# Notes\n\nThe freezer is too warm.")]
    [InlineData("write_markdown", "# Notes\n\nThe freezer is cold.\n\n:: HomeBlaze.Components.Card Title=New\nNew card.\n::")]
    public async Task WhenAnAgentIsAnOperator_ThenThePageWritingToolsChangeTextAndLayoutBlocks(string toolName, string expected)
    {
        // Arrange
        var (root, storage, services) = await CreateGraphAsync();
        var tools = CreateTools(services, root, accessPolicy: TestAccessPolicies.Operator(root));
        object input = toolName == "edit_markdown"
            ? new { path = NotesPath, old_text = "cold", new_text = "too warm" }
            : new { path = NotesPath, content = expected };

        // Act
        var result = await CallAsync(tools[toolName], input);

        // Assert
        Assert.True(result.GetProperty("success").GetBoolean(), result.ToString());
        Assert.Equal(expected, ReadFile("Notes.md"));
        Assert.Equal(expected, GetNotes(storage).Content);
    }

    [Theory]
    [InlineData("edit_markdown", "ReplaceText")]
    [InlineData("write_markdown", "ReplaceContent")]
    public async Task WhenAReaderUsesAMarkdownTool_ThenTheOperationIsRefusedAndNothingIsWritten(string toolName, string operationName)
    {
        // Arrange
        var (root, storage, services) = await CreateGraphAsync();
        var tools = CreateTools(services, root, accessPolicy: TestAccessPolicies.Create(BuiltInRoles.ReaderName, root));
        object input = toolName == "edit_markdown"
            ? new { path = NotesPath, old_text = "cold", new_text = "too warm" }
            : new { path = NotesPath, content = "# Rewritten" };

        // Act
        var result = await CallAsync(tools[toolName], input);

        // Assert
        Assert.Equal($"Operation '{operationName}' is not permitted. The access policy does not allow it.", result.GetProperty("error").GetString());
        Assert.Equal("# Notes\n\nThe freezer is cold.", ReadFile("Notes.md"));
        Assert.Equal("# Notes\n\nThe freezer is cold.", GetNotes(storage).Content);
    }

    [Theory]
    [InlineData("edit_markdown")]
    [InlineData("write_markdown")]
    public async Task WhenTheTargetIsNotAMarkdownFile_ThenTheToolRefusesIt(string toolName)
    {
        // Arrange
        var (root, _, services) = await CreateGraphAsync();
        var tools = CreateTools(services, root);

        // Act
        var result = await CallAsync(tools[toolName], new { path = DocsPath, old_text = "a", new_text = "b", content = "c" });

        // Assert
        Assert.Equal($"'{DocsPath}' is not a Markdown file.", result.GetProperty("error").GetString());
    }

    [Fact]
    public async Task WhenThePathDoesNotExist_ThenTheToolReturnsAnError()
    {
        // Arrange
        var (root, _, services) = await CreateGraphAsync();
        var tools = CreateTools(services, root);

        // Act
        var result = await CallAsync(tools["write_markdown"], new { path = "/Storage/Missing.md", content = "# New" });

        // Assert
        Assert.Equal("Subject not found.", result.GetProperty("error").GetString());
    }

    [Fact]
    public async Task WhenAnArgumentIsMissing_ThenTheToolNamesIt()
    {
        // Arrange
        var (root, _, services) = await CreateGraphAsync();
        var tools = CreateTools(services, root);

        // Act
        var result = await CallAsync(tools["edit_markdown"], new { path = NotesPath, old_text = "cold" });

        // Assert
        Assert.Equal("Missing parameter 'new_text'.", result.GetProperty("error").GetString());
        Assert.Equal("# Notes\n\nThe freezer is cold.", ReadFile("Notes.md"));
    }

    [Fact]
    public async Task WhenAnAgentChangesOrAddsABlock_ThenTheToolsReturnTheBlockRuleAndTheFilesAreUnchanged()
    {
        // Arrange
        var (root, _, services) = await CreateGraphAsync();
        var tools = CreateTools(services, root);
        WriteFile("Notes.md", "# Notes\n\n:: HomeBlaze.Samples.Motor#motor TargetSpeed=1000\n::\n\nThe freezer is cold.");

        // Act
        var edit = await CallAsync(tools["edit_markdown"], new { path = NotesPath, old_text = "is cold.", new_text = "is cold.\n\n:: HomeBlaze.Samples.Motor#other\n::" });
        var write = await CallAsync(tools["write_markdown"], new { path = NotesPath, content = "# Notes\n\nNo motor any more." });

        // Assert
        Assert.StartsWith("Only layout blocks can be added", edit.GetProperty("error").GetString());
        Assert.StartsWith("Only layout blocks can be added", write.GetProperty("error").GetString());
        Assert.Equal("# Notes\n\n:: HomeBlaze.Samples.Motor#motor TargetSpeed=1000\n::\n\nThe freezer is cold.", ReadFile("Notes.md"));
        Assert.False(File.Exists(Path.Combine(_directory.FullName, "New.md")));
    }

    [Fact]
    public async Task WhenTheOperationRejectsAnArgument_ThenItsMessageIsReturned()
    {
        // Arrange
        var (root, _, services) = await CreateGraphAsync();
        var tools = CreateTools(services, root);

        // Act
        var edit = await CallAsync(tools["edit_markdown"], new { path = NotesPath, old_text = "hot", new_text = "warm" });

        // Assert
        Assert.StartsWith("The text to replace was not found in Notes.md.", edit.GetProperty("error").GetString());
    }

    [Fact]
    public async Task WhenAnAgentHoldsReader_ThenItsToolSetLeavesTheMarkdownToolsOut()
    {
        // Arrange
        var (root, _, services) = await CreateGraphAsync();
        var agentTools = CreateTools(services, root);
        var externalTools = new McpToolFactory(root, HomeBlazeMcpConfigurationFactory.Create(services, () => root, TestAccessPolicies.AllowAll(root)))
            .CreateTools().ToDictionary(tool => tool.Name);
        var readerTools = AgentToolNames.Derive(TestAccessPolicies.CreatePolicy(BuiltInRoles.ReaderName, root), webTools: []);

        // Act
        var toolSet = AgentToolSet.Create(agentTools.Values.ToList(), readerTools, CreateMemoryTool(), maxToolCalls: 5, progress: null);

        // Assert
        string[] markdownTools = ["edit_markdown", "write_markdown"];
        Assert.All(markdownTools, name => Assert.DoesNotContain(name, toolSet.Tools.Select(tool => tool.Name)));
        Assert.All(markdownTools, name => Assert.Same(McpToolAnnotations.Destructive, agentTools[name].Annotations));
        Assert.All(markdownTools, name => Assert.Contains(name, externalTools.Keys));
    }

    [Fact]
    public async Task WhenAnAgentUsesAMarkdownTool_ThenTheCallIsRecordedAndCountsAgainstTheBudget()
    {
        // Arrange
        var (root, _, services) = await CreateGraphAsync();
        var available = CreateTools(services, root).Values.ToList();
        var toolSet = AgentToolSet.Create(available, ["edit_markdown"], CreateMemoryTool(), maxToolCalls: 1, progress: null);
        var edit = toolSet.Tools.Single(tool => tool.Name == "edit_markdown");

        // Act
        var first = await CallAsync(edit, new { path = NotesPath, old_text = "cold", new_text = "warm" });
        var second = await CallAsync(edit, new { path = NotesPath, old_text = "warm", new_text = "hot" });

        // Assert
        Assert.Equal(["edit_markdown", "update_memory"], toolSet.Tools.Select(tool => tool.Name));
        Assert.True(first.GetProperty("success").GetBoolean());
        Assert.Contains("budget", second.GetProperty("error").GetString());
        Assert.Equal("# Notes\n\nThe freezer is warm.", ReadFile("Notes.md"));
        Assert.Equal(["edit_markdown", "edit_markdown"], toolSet.Calls.Select(call => call.Name));
        Assert.Equal([false, true], toolSet.Calls.Select(call => call.IsError));
    }

    [Fact]
    public async Task WhenAnAgentCallsReplaceTextThroughInvokeOperation_ThenThePageIsChanged()
    {
        // Arrange
        var (root, storage, services) = await CreateGraphAsync();
        var available = CreateTools(services, root).Values.ToList();
        var toolSet = AgentToolSet.Create(available, ["invoke_operation"], CreateMemoryTool(), maxToolCalls: 5, progress: null);
        var invokeOperation = toolSet.Tools.Single(tool => tool.Name == "invoke_operation");

        // Act
        var result = await CallAsync(invokeOperation, new
        {
            path = NotesPath,
            method = "ReplaceText",
            parameters = new { oldText = "cold", newText = "at -18 °C" }
        });

        // Assert
        Assert.True(result.GetProperty("success").GetBoolean());
        Assert.Equal("# Notes\n\nThe freezer is at -18 °C.", GetNotes(storage).Content);
        Assert.Equal("invoke_operation", Assert.Single(toolSet.Calls).Name);
    }

    private async Task<(AgentTestRoot Root, FluentStorageContainer Storage, IServiceProvider Services)> CreateGraphAsync()
    {
        WriteFile("Notes.md", "# Notes\n\nThe freezer is cold.");
        WriteFile("Docs/Readme.md", "# Readme");

        var typeProvider = new TypeProvider();
        typeProvider.AddAssembly(typeof(FluentStorageContainer).Assembly);
        typeProvider.AddAssembly(typeof(Card).Assembly);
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
        services.AddSingleton(_ => new AuthorizationService(context, () => root));
        var serviceProvider = services.BuildServiceProvider();
        _serviceProviders.Add(serviceProvider);

        var storage = new FluentStorageContainer(typeRegistry, serviceProvider.GetRequiredService<ConfigurableSubjectSerializer>(), serviceProvider)
        {
            ConnectionString = _directory.FullName,
            EnableFileWatching = false
        };
        _storages.Add(storage);

        root = new AgentTestRoot(context) { Children = new Dictionary<string, IInterceptorSubject> { ["Storage"] = storage } };
        await storage.ConnectAsync(CancellationToken.None);
        return (root, storage, serviceProvider);
    }

    private static Dictionary<string, McpToolInfo> CreateTools(
        IServiceProvider services, AgentTestRoot root, IMcpAccessPolicy? accessPolicy = null)
    {
        var configuration = HomeBlazeMcpConfigurationFactory.Create(services, () => root, accessPolicy ?? TestAccessPolicies.Operator(root));
        return new McpToolFactory(root, configuration).CreateTools().ToDictionary(tool => tool.Name);
    }

    private static async Task<JsonElement> CallAsync(McpToolInfo tool, object input) =>
        JsonSerializer.SerializeToElement(await tool.Handler(JsonSerializer.SerializeToElement(input), CancellationToken.None));

    private static McpToolInfo CreateMemoryTool() => new()
    {
        Name = "update_memory",
        Description = "update_memory",
        InputSchema = JsonSerializer.SerializeToElement(new { type = "object" }),
        Handler = (_, _) => Task.FromResult<object?>(null)
    };

    private static MarkdownFile GetNotes(FluentStorageContainer storage) => Assert.IsType<MarkdownFile>(storage.Children["Notes.md"]);

    private void WriteFile(string relativePath, string content)
    {
        var fullPath = Path.Combine(_directory.FullName, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, content);
    }

    private string ReadFile(string relativePath) => File.ReadAllText(Path.Combine(_directory.FullName, relativePath));

    public void Dispose()
    {
        foreach (var storage in _storages)
        {
            storage.Dispose();
        }

        foreach (var serviceProvider in _serviceProviders)
        {
            serviceProvider.Dispose();
        }

        _directory.Delete(recursive: true);
    }
}
