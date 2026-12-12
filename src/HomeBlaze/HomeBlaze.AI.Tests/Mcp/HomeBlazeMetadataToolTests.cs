using System.Collections.Immutable;
using System.Text.Json;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.AI.Agents;
using HomeBlaze.AI.Mcp;
using HomeBlaze.AI.Tests.Agents;
using HomeBlaze.Authorization;
using HomeBlaze.Services;
using HomeBlaze.Services.Metadata;
using HomeBlaze.Storage;
using HomeBlaze.Storage.Abstractions.Metadata;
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
using Xunit;

namespace HomeBlaze.AI.Tests.Mcp;

public sealed class HomeBlazeMetadataToolTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("homeblaze-metadata-tools-");
    private readonly List<FluentStorageContainer> _storages = [];

    [Theory]
    [InlineData(false, "/Storage", "SetMetadata")]
    [InlineData(true, "/Storage", "SetMetadata")]
    [InlineData(false, "/Storage", "SetOrder")]
    [InlineData(true, "/Storage/Docs", "SetOrder")]
    public async Task WhenAClientChangesMetadataOrTheOrderOfAFolder_ThenItIsRefusedAndNothingIsWritten(bool isAgent, string path, string method)
    {
        // Arrange
        WriteFile("Docs/Pump.json", """{ "speed": 1 }""");
        WriteFile("Docs/Readme.md", "# Readme");
        var (tools, _) = await CreateToolsAsync(isAgent);
        var names = path == "/Storage" ? new[] { "Docs" } : new[] { "Readme.md" };
        object parameters = method == "SetMetadata"
            ? new { path = "Docs/Pump.json", values = new { navTitle = "Pump" } }
            : new { names };

        // Act
        var result = await CallAsync(tools["invoke_operation"], new { path, method, parameters });

        // Assert
        Assert.Equal(
            $"'{method}' cannot be called through MCP: metadata and the order of children are changed in the HomeBlaze UI.",
            result.GetProperty("error").GetString());
        Assert.Empty(Directory.GetFiles(_directory.FullName, "*metadata.json", SearchOption.AllDirectories));
    }

    [Theory]
    [InlineData("/Storage", "SearchMetadata")]
    [InlineData("/Storage", "GetOrder")]
    [InlineData("/Storage/Docs", "GetOrder")]
    public async Task WhenAClientSearchesMetadataOrReadsTheOrderOfAFolder_ThenItIsRefused(string path, string method)
    {
        // Arrange
        WriteFile("Docs/Pump.json", """{ "speed": 1 }""");
        WriteFile("Docs/Pump.metadata.json", """{ "tags": ["pumps"] }""");
        var (tools, _) = await CreateToolsAsync();

        // Act
        var result = await CallAsync(tools["invoke_query"], new { path, method });

        // Assert
        Assert.Equal(
            $"'{method}' cannot be called through MCP; read the metadata of a subject with get_property.",
            result.GetProperty("error").GetString());
    }

    [Fact]
    public async Task WhenTheMetadataOfAFolderHasAnOrder_ThenTheToolsShowItWithoutTheOrder()
    {
        // Arrange
        WriteFile("Docs/Pump.json", """{ "speed": 1 }""");
        WriteFile("Secret/Valve.json", """{ "speed": 3 }""");
        WriteFile("Agent.json", $$"""{ "$type": "{{typeof(LlmAgent).FullName}}" }""");
        WriteFile(".metadata.json", """{ "navTitle": "Root", "order": ["Secret", "Agent", "Docs"] }""");
        var (tools, storage) = await CreateToolsAsync(createAccessPolicy: root => TestAccessPolicies.Create(HiddenSecretRole.Name, root, HiddenSecretRole));

        // Act
        var metadata = await CallAsync(tools["get_property"], new { path = "/Storage/HomeBlaze:Metadata" });
        var browseResult = await CallAsync(tools["browse"], new { path = "/Storage", depth = 0, includeProperties = true, format = "json" });

        // Assert
        Assert.Equal(["Secret", "Agent", "Docs"], storage.GetMetadata()![MetadataKeys.Order].EnumerateArray().Select(name => name.GetString()));
        Assert.Equal("Root", metadata.GetProperty("value").GetProperty("navTitle").GetString());
        Assert.False(metadata.GetProperty("value").TryGetProperty("order", out _));
        var browsedMetadata = browseResult.GetProperty("result").GetProperty("properties").GetProperty("HomeBlaze:Metadata").GetProperty("value");
        Assert.Equal("Root", browsedMetadata.GetProperty("navTitle").GetString());
        Assert.False(browsedMetadata.TryGetProperty("order", out _));
    }

    [Fact]
    public async Task WhenMetadataWasRemoved_ThenBrowseLeavesItOut()
    {
        // Arrange
        WriteFile("Docs/Pump.json", """{ "speed": 1 }""");
        WriteFile("Docs/Pump.metadata.json", """{ "navTitle": "Pump", "$properties": { "FileSize": { "comment": "grows" } } }""");
        var (tools, storage) = await CreateToolsAsync();

        // Act
        await storage.SetMetadataAsync("Docs/Pump.json", null, JsonElement.Parse("""{ "navTitle": null }"""), CancellationToken.None);
        await storage.SetMetadataAsync("Docs/Pump.json", "FileSize", JsonElement.Parse("""{ "comment": null }"""), CancellationToken.None);
        var browseResult = await CallAsync(tools["browse"], new
        {
            path = "/Storage/Docs/Pump.json", depth = 0, includeProperties = true, includeAttributes = true, format = "json"
        });

        // Assert
        var properties = browseResult.GetProperty("result").GetProperty("properties");
        Assert.False(properties.TryGetProperty("HomeBlaze:Metadata", out _));
        Assert.DoesNotContain(
            properties.GetProperty("FileSize").TryGetProperty("attributes", out var attributes) ? attributes.EnumerateArray().ToArray() : [],
            item => item.GetProperty("name").GetString() == "HomeBlaze:Metadata");
    }

    [Fact]
    public async Task WhenSetPropertyWritesMetadata_ThenItIsRefused()
    {
        // Arrange
        WriteFile("Docs/Pump.json", """{ "speed": 1 }""");
        WriteFile("Docs/Pump.metadata.json", """{ "navTitle": "Pump" }""");
        var (tools, _) = await CreateToolsAsync();

        // Act
        var result = await CallAsync(tools["set_property"], new { path = "/Storage/Docs/Pump.json/HomeBlaze:Metadata", value = new { navTitle = "Other" } });

        // Assert
        Assert.Contains("not writable", result.GetProperty("error").GetString());
    }

    [Fact]
    public async Task WhenTheMethodsAreListed_ThenTheyAreForAgentsOnly()
    {
        // Arrange
        WriteFile("Docs/Readme.md", "# Readme");
        var (_, storage) = await CreateToolsAsync();
        var folder = (VirtualFolder)storage.Children["Docs"];

        // Act
        var storageMethodsForPeople = storage.TryGetRegisteredSubject()!.GetAllMethods(browsableOnly: true);
        var storageMethodsForAgents = storage.TryGetRegisteredSubject()!.GetAllMethods(browsableOnly: false);
        var folderMethodsForPeople = folder.TryGetRegisteredSubject()!.GetAllMethods(browsableOnly: true);
        var folderMethodsForAgents = folder.TryGetRegisteredSubject()!.GetAllMethods(browsableOnly: false);

        // Assert
        Assert.DoesNotContain(storageMethodsForPeople, method => method.Title is "Set Metadata" or "Get Order" or "Set Order");
        Assert.DoesNotContain(folderMethodsForPeople, method => method.Title is "Get Order" or "Set Order");
        Assert.Contains(storageMethodsForAgents, method => method.Title == "Set Metadata");
        Assert.Contains(folderMethodsForAgents, method => method.Title == "Set Order");
    }

    [Theory]
    [InlineData("/Storage")]
    [InlineData("/Storage/Docs")]
    public async Task WhenTheCreateOperationThatOpensADialogIsCalledThroughTheTools_ThenItIsNotListedAndIsRefused(string path)
    {
        // Arrange
        WriteFile("Docs/Readme.md", "# Readme");
        var (tools, _) = await CreateToolsAsync();

        // Act
        var methods = await CallAsync(tools["list_methods"], new { path });
        var browse = await CallAsync(tools["browse"], new { path, depth = 0, includeMethods = true, format = "json" });
        var result = await CallAsync(tools["invoke_operation"], new { path, method = "Create" });

        // Assert
        var names = methods.GetProperty("methods").EnumerateArray().Select(method => method.GetProperty("name").GetString()).ToArray();
        Assert.Contains("CreateMarkdownFile", names);
        Assert.DoesNotContain("Create", names);
        var listedMethods = browse.GetProperty("result").GetProperty("methods").EnumerateArray().Select(method => method.GetString()).ToArray();
        Assert.Contains("CreateMarkdownFile", listedMethods);
        Assert.DoesNotContain("Create", listedMethods);
        Assert.Equal(
            "'Create' can only be completed by a person in the HomeBlaze UI and cannot be called through MCP.",
            result.GetProperty("error").GetString());
    }

    private static readonly AuthorizationRole HiddenSecretRole = new()
    {
        Name = "NoSecret",
        Includes = [BuiltInRoles.OperatorName],
        Deny = [new PermissionRule { Paths = ["Storage/Secret/**"], Actions = [PermissionAction.Read] }]
    };

    private async Task<(Dictionary<string, McpToolInfo> Tools, FluentStorageContainer Storage)> CreateToolsAsync(
        bool isAgent = false, Func<IInterceptorSubject, IMcpAccessPolicy>? createAccessPolicy = null)
    {
        var (tools, storage, _) = await CreateToolsWithConfigurationAsync(
            createAccessPolicy ?? (isAgent ? TestAccessPolicies.Operator : TestAccessPolicies.Everything));
        return (tools, storage);
    }

    private async Task<(Dictionary<string, McpToolInfo> Tools, FluentStorageContainer Storage, McpServerConfiguration Configuration)>
        CreateToolsWithConfigurationAsync(Func<IInterceptorSubject, IMcpAccessPolicy> createAccessPolicy)
    {
        var typeProvider = new TypeProvider();
        typeProvider.AddAssembly(typeof(FluentStorageContainer).Assembly);
        typeProvider.AddAssembly(typeof(MetadataSearchTestDevice).Assembly);
        typeProvider.AddAssembly(typeof(LlmAgent).Assembly);
        var typeRegistry = new SubjectTypeRegistry(typeProvider);

        var services = new ServiceCollection();
        var context = SubjectContextFactory.Create(services);
        services.AddSingleton(typeProvider);
        services.AddSingleton(typeRegistry);
        services.AddSingleton(context);
        services.AddSingleton<SubjectFactory>();
        services.AddSingleton<ConfigurableSubjectSerializer>();
        AgentTestRoot? root = null;
        var pathResolver = new SubjectPathResolver(context, () => root);
        context.AddService<ISubjectPathResolver>(pathResolver);
        services.AddSingleton(pathResolver);
        services.AddSingleton<MarkdownContentParser>();
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddSingleton(AgentTestContext.CreateServices(new AgentTestRoot()));
        var serviceProvider = services.BuildServiceProvider();

        var storage = new FluentStorageContainer(typeRegistry, serviceProvider.GetRequiredService<ConfigurableSubjectSerializer>(), serviceProvider)
        {
            ConnectionString = _directory.FullName,
            EnableFileWatching = false
        };
        _storages.Add(storage);

        root = new AgentTestRoot(context) { Children = new Dictionary<string, IInterceptorSubject> { ["Storage"] = storage } };
        await storage.ConnectAsync(CancellationToken.None);
        var configuration = HomeBlazeMcpConfigurationFactory.Create(serviceProvider, () => root, isReadOnly: false, createAccessPolicy(root));
        return (new McpToolFactory(root, configuration).CreateTools().ToDictionary(tool => tool.Name), storage, configuration);
    }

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
public partial class MetadataSearchTestDevice : IConfigurable
{
    [Configuration]
    public partial string? Host { get; set; }

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
