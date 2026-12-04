using System.Collections.Immutable;
using System.Text.Json;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.AI.Agents.ClaudeCli;
using HomeBlaze.AI.Mcp;
using HomeBlaze.AI.Tests.Agents;
using HomeBlaze.Authorization;
using HomeBlaze.Authorization.Abstractions;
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

    private const string FolderPropertyMessage = "A folder and the root of a storage have metadata of their own, but their properties have none.";

    private const string NoMetadataMessage =
        "Only a storage, its folders, the subjects of its JSON files and the subjects and properties inside them have metadata.";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenMetadataIsSetThroughTheStorage_ThenBrowseAndGetPropertyShowIt(bool isAgent)
    {
        // Arrange
        WriteFile("Docs/Pump.json", """{ "speed": 1 }""");
        var (tools, _) = await CreateToolsAsync(isAgent);

        // Act
        var subjectResult = await CallAsync(tools["invoke_operation"], new
        {
            path = "/Storage",
            method = "SetMetadata",
            parameters = new { path = "Docs/Pump.json", values = new { navTitle = "Pump" } }
        });
        var propertyResult = await CallAsync(tools["invoke_operation"], new
        {
            path = "/Storage",
            method = "SetMetadata",
            parameters = new { path = "/Docs/Pump.json", property = "FileSize", values = new { comment = "grows" } }
        });
        var browseResult = await CallAsync(tools["browse"], new
        {
            path = "/Storage/Docs/Pump.json", depth = 0, includeProperties = true, includeAttributes = true, format = "json"
        });
        var subjectMetadata = await CallAsync(tools["get_property"], new { path = "/Storage/Docs/Pump.json/HomeBlaze:Metadata" });
        var propertyMetadata = await CallAsync(tools["get_property"], new { path = "/Storage/Docs/Pump.json/FileSize@HomeBlaze:Metadata" });

        // Assert
        Assert.True(subjectResult.GetProperty("success").GetBoolean());
        Assert.True(propertyResult.GetProperty("success").GetBoolean());
        var properties = browseResult.GetProperty("result").GetProperty("properties");
        Assert.Equal("Pump", properties.GetProperty("HomeBlaze:Metadata").GetProperty("value").GetProperty("navTitle").GetString());
        var attribute = Assert.Single(properties.GetProperty("FileSize").GetProperty("attributes").EnumerateArray(),
            item => item.GetProperty("name").GetString() == "HomeBlaze:Metadata");
        Assert.Equal("grows", attribute.GetProperty("value").GetProperty("comment").GetString());
        Assert.Equal("Pump", subjectMetadata.GetProperty("value").GetProperty("navTitle").GetString());
        Assert.Equal("grows", propertyMetadata.GetProperty("value").GetProperty("comment").GetString());
    }

    [Fact]
    public async Task WhenAReaderSetsMetadata_ThenTheOperationIsNotPermittedAndNothingIsWritten()
    {
        // Arrange
        WriteFile("Docs/Pump.json", """{ "speed": 1 }""");
        var (tools, _) = await CreateToolsAsync(createAccessPolicy: root => TestAccessPolicies.Create(BuiltInRoles.ReaderName, root));

        // Act
        var result = await CallAsync(tools["invoke_operation"], new
        {
            path = "/Storage", method = "SetMetadata", parameters = new { path = "Docs/Pump.json", values = new { navTitle = "Pump" } }
        });

        // Assert
        Assert.Equal("Operation 'SetMetadata' is not permitted. The access policy does not allow it.", result.GetProperty("error").GetString());
        Assert.False(File.Exists(Path.Combine(_directory.FullName, "Docs", "Pump.metadata.json")));
    }

    [Theory]
    [InlineData(null, "/Storage/Docs/Pump.json/HomeBlaze:Metadata", "Metadata of 'Docs/Pump.json' is not writable.")]
    [InlineData("FileSize", "/Storage/Docs/Pump.json/FileSize@HomeBlaze:Metadata", "Metadata of property 'FileSize' of 'Docs/Pump.json' is not writable.")]
    public async Task WhenARoleMayRunSetMetadataButNotWriteMetadata_ThenItIsRefusedAndTheTargetStillHasNoMetadata(
        string? property, string metadataPath, string expectedError)
    {
        // Arrange
        WriteFile("Docs/Pump.json", """{ "speed": 1 }""");
        var role = new AuthorizationRole
        {
            Name = "NoMetadataWrites",
            Includes = [BuiltInRoles.OperatorName],
            Deny = [new PermissionRule { Tags = [MemberTags.Metadata], Actions = [PermissionAction.Write] }]
        };
        var (tools, storage) = await CreateToolsAsync(createAccessPolicy: root => TestAccessPolicies.Create(role.Name, root, role));

        // Act
        var result = await CallAsync(tools["invoke_operation"], new
        {
            path = "/Storage", method = "SetMetadata", parameters = new { path = "Docs/Pump.json", property, values = new { comment = "x" } }
        });
        var metadata = await CallAsync(tools["get_property"], new { path = metadataPath });

        // Assert
        Assert.Equal(expectedError, result.GetProperty("error").GetString());
        Assert.StartsWith("Path not found", metadata.GetProperty("error").GetString());
        var pump = ((VirtualFolder)storage.Children["Docs"]).Children["Pump.json"];
        Assert.Null(pump.GetMetadata());
        Assert.Null(pump.TryGetRegisteredSubject()!.TryGetProperty("FileSize")!.GetMetadata());
        Assert.False(File.Exists(Path.Combine(_directory.FullName, "Docs", "Pump.metadata.json")));
    }

    [Theory]
    [InlineData("SetOrder", null)]
    [InlineData("SetMetadata", null)]
    [InlineData("SetMetadata", "FileSize")]
    public async Task WhenAWriteOfMetadataIsRefused_ThenNoPropertyIsAddedToTheTarget(string method, string? property)
    {
        // Arrange
        WriteFile("Docs/Pump.json", """{ "speed": 1 }""");
        var role = new AuthorizationRole
        {
            Name = "no-metadata-writes",
            Includes = [BuiltInRoles.OperatorName],
            Deny = [new PermissionRule { Tags = [MemberTags.Metadata], Actions = [PermissionAction.Write] }]
        };
        var (tools, storage) = await CreateToolsAsync(createAccessPolicy: root => TestAccessPolicies.Create(role.Name, root, role));
        var docs = (VirtualFolder)storage.Children["Docs"];
        var target = (method == "SetOrder" ? docs : docs.Children["Pump.json"]).TryGetRegisteredSubject()!;
        var propertiesBefore = target.Properties;

        // Act
        var result = method == "SetOrder"
            ? await CallAsync(tools["invoke_operation"], new { path = "/Storage/Docs", method, parameters = new { names = new[] { "Pump.json" } } })
            : await SetPumpMetadataAsync(tools, property);

        // Assert
        Assert.Contains("is not writable", result.GetProperty("error").GetString());
        Assert.Equal(propertiesBefore.AsEnumerable(), target.Properties.AsEnumerable());
    }

    [Fact]
    public async Task WhenAFirstWriteOfMetadataIsAllowed_ThenItAddsTheMetadata()
    {
        // Arrange
        WriteFile("Docs/Pump.json", """{ "speed": 1 }""");
        var (tools, storage) = await CreateToolsAsync(isAgent: true);
        var docs = (VirtualFolder)storage.Children["Docs"];
        var pump = docs.Children["Pump.json"].TryGetRegisteredSubject()!;
        var hadMetadata = docs.GetMetadata() is not null || pump.Subject.GetMetadata() is not null;

        // Act
        var order = await CallAsync(tools["invoke_operation"], new { path = "/Storage/Docs", method = "SetOrder", parameters = new { names = new[] { "Pump.json" } } });
        var subjectMetadata = await SetPumpMetadataAsync(tools, null);
        var propertyMetadata = await SetPumpMetadataAsync(tools, "FileSize");

        // Assert
        Assert.False(hadMetadata);
        Assert.True(order.GetProperty("success").GetBoolean());
        Assert.True(subjectMetadata.GetProperty("success").GetBoolean());
        Assert.True(propertyMetadata.GetProperty("success").GetBoolean());
        Assert.NotNull(docs.GetMetadata());
        Assert.Equal("x", pump.Subject.GetMetadata()!["comment"].GetString());
        Assert.Equal("x", pump.TryGetProperty("FileSize")!.GetMetadata()!["comment"].GetString());
    }

    [Fact]
    public async Task WhenARoleMayNotWriteMetadataThatExists_ThenItIsKept()
    {
        // Arrange
        WriteFile("Docs/Pump.json", """{ "speed": 1 }""");
        WriteFile("Docs/Pump.metadata.json", """{ "navTitle": "Pump" }""");
        var role = new AuthorizationRole
        {
            Name = "NoMetadataWrites",
            Includes = [BuiltInRoles.OperatorName],
            Deny = [new PermissionRule { Paths = ["**/" + KnownAttributes.Metadata], Actions = [PermissionAction.Write] }]
        };
        var (tools, _) = await CreateToolsAsync(createAccessPolicy: root => TestAccessPolicies.Create(role.Name, root, role));

        // Act
        var result = await CallAsync(tools["invoke_operation"], new
        {
            path = "/Storage", method = "SetMetadata", parameters = new { path = "Docs/Pump.json", values = new { navTitle = "Other" } }
        });
        var metadata = await CallAsync(tools["get_property"], new { path = "/Storage/Docs/Pump.json/HomeBlaze:Metadata" });

        // Assert
        Assert.Equal("Metadata of 'Docs/Pump.json' is not writable.", result.GetProperty("error").GetString());
        Assert.Equal("Pump", metadata.GetProperty("value").GetProperty("navTitle").GetString());
    }

    [Theory]
    [InlineData(PumpFileSizeMetadataPath, false)]
    [InlineData(PumpFileSizeMetadataPath, true)]
    [InlineData(PumpMetadataPath, false)]
    [InlineData(PumpMetadataPath, true)]
    public async Task WhenARoleDeniesWritingMetadataByPath_ThenOnlyThatMemberIsRefusedWhetherOrNotItHasMetadata(string deniedPath, bool hasMetadata)
    {
        // Arrange
        WriteFile("Docs/Pump.json", """{ "speed": 1 }""");
        if (hasMetadata)
        {
            WriteFile("Docs/Pump.metadata.json", """{ "navTitle": "Pump", "$properties": { "FileSize": { "comment": "grows" } } }""");
        }

        var role = new AuthorizationRole
        {
            Name = "DeniedMetadataPath",
            Includes = [BuiltInRoles.OperatorName],
            Deny = [new PermissionRule { Paths = [deniedPath], Actions = [PermissionAction.Write] }]
        };
        var (tools, _) = await CreateToolsAsync(createAccessPolicy: root => TestAccessPolicies.Create(role.Name, root, role));

        // Act
        var propertyResult = await SetPumpMetadataAsync(tools, "FileSize");
        var subjectResult = await SetPumpMetadataAsync(tools, null);

        // Assert
        Assert.Equal(deniedPath == PumpFileSizeMetadataPath, propertyResult.TryGetProperty("error", out _));
        Assert.Equal(deniedPath == PumpMetadataPath, subjectResult.TryGetProperty("error", out _));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenARoleAllowsWritingTheMetadataOfAPropertyByPath_ThenTheFirstAndLaterWritesSucceed(bool hasMetadata)
    {
        // Arrange
        WriteFile("Docs/Pump.json", """{ "speed": 1 }""");
        if (hasMetadata)
        {
            WriteFile("Docs/Pump.metadata.json", """{ "$properties": { "FileSize": { "comment": "grows" } } }""");
        }

        var role = new AuthorizationRole
        {
            Name = "FileSizeMetadataOnly",
            Includes = [BuiltInRoles.ReaderName],
            Allow =
            [
                new PermissionRule { Paths = ["**/SetMetadata"], Actions = [AuthorizationActions.Execute] },
                new PermissionRule { Paths = [PumpFileSizeMetadataPath], Actions = [PermissionAction.Write] }
            ]
        };
        var (tools, storage) = await CreateToolsAsync(createAccessPolicy: root => TestAccessPolicies.Create(role.Name, root, role));

        // Act
        var first = await SetPumpMetadataAsync(tools, "FileSize");
        var second = await SetPumpMetadataAsync(tools, "FileSize");
        var subjectResult = await SetPumpMetadataAsync(tools, null);

        // Assert
        Assert.True(first.GetProperty("success").GetBoolean());
        Assert.True(second.GetProperty("success").GetBoolean());
        Assert.Equal("Metadata of 'Docs/Pump.json' is not writable.", subjectResult.GetProperty("error").GetString());
        var pump = ((VirtualFolder)storage.Children["Docs"]).Children["Pump.json"];
        Assert.Equal("x", pump.TryGetRegisteredSubject()!.TryGetProperty("FileSize")!.GetMetadata()!["comment"].GetString());
    }

    private const string PumpMetadataPath = "Storage/Docs/Pump.json/HomeBlaze:Metadata";

    private const string PumpFileSizeMetadataPath = "Storage/Docs/Pump.json/FileSize@HomeBlaze:Metadata";

    private static Task<JsonElement> SetPumpMetadataAsync(Dictionary<string, McpToolInfo> tools, string? property) =>
        CallAsync(tools["invoke_operation"], new
        {
            path = "/Storage", method = "SetMetadata", parameters = new { path = "Docs/Pump.json", property, values = new { comment = "x" } }
        });

    [Fact]
    public async Task WhenARoleHidesABranch_ThenSetMetadataRefusesItsSubjectsAsMissingOnes()
    {
        // Arrange
        WriteFile("Docs/Pump.json", """{ "speed": 1 }""");
        var role = new AuthorizationRole
        {
            Name = "NoDocs",
            Includes = [BuiltInRoles.OperatorName],
            Deny = [new PermissionRule { Paths = ["Storage/Docs/**"], Actions = [PermissionAction.Read] }]
        };
        var (tools, storage) = await CreateToolsAsync(createAccessPolicy: root => TestAccessPolicies.Create(role.Name, root, role));

        // Act
        var result = await CallAsync(tools["invoke_operation"], new
        {
            path = "/Storage", method = "SetMetadata", parameters = new { path = "Docs/Pump.json", values = new { navTitle = "Pump" } }
        });

        // Assert
        Assert.Equal("No subject at 'Docs/Pump.json' in this storage.", result.GetProperty("error").GetString());
        Assert.Null(((VirtualFolder)storage.Children["Docs"]).Children["Pump.json"].TryGetRegisteredSubject()!.TryGetProperty(KnownAttributes.Metadata));
    }

    [Fact]
    public async Task WhenMetadataWasRemoved_ThenBrowseLeavesItOut()
    {
        // Arrange
        WriteFile("Docs/Pump.json", """{ "speed": 1 }""");
        WriteFile("Docs/Pump.metadata.json", """{ "navTitle": "Pump", "$properties": { "FileSize": { "comment": "grows" } } }""");
        var (tools, storage) = await CreateToolsAsync();

        // Act
        await storage.SetMetadataAsync("Docs/Pump.json", null, JsonElement.Parse("""{ "navTitle": null }"""), UnrestrictedPermissions.Instance, CancellationToken.None);
        await storage.SetMetadataAsync("Docs/Pump.json", "FileSize", JsonElement.Parse("""{ "comment": null }"""), UnrestrictedPermissions.Instance, CancellationToken.None);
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
    public async Task WhenTheOrderIsSetAndRead_ThenTheNamesComeFirst()
    {
        // Arrange
        WriteFile("Docs/Pump.json", """{ "speed": 1 }""");
        WriteFile("Logs/info.md", "# Info");
        WriteFile("Logs/debug.md", "# Debug");
        var (tools, _) = await CreateToolsAsync();

        // Act
        var setRootOrder = await CallAsync(tools["invoke_operation"], new { path = "/Storage", method = "SetOrder", parameters = new { names = new[] { "Logs" } } });
        var rootOrder = await CallAsync(tools["invoke_query"], new { path = "/Storage", method = "GetOrder" });
        var setFolderOrder = await CallAsync(tools["invoke_operation"], new { path = "/Storage/Logs", method = "SetOrder", parameters = new { names = new[] { "info.md" } } });
        var folderOrder = await CallAsync(tools["invoke_query"], new { path = "/Storage/Logs", method = "GetOrder" });

        // Assert
        Assert.True(setRootOrder.GetProperty("success").GetBoolean());
        Assert.Equal(["Logs", "Docs"], rootOrder.GetProperty("result").EnumerateArray().Select(name => name.GetString()));
        Assert.True(setFolderOrder.GetProperty("success").GetBoolean());
        Assert.Equal(["info.md", "debug.md"], folderOrder.GetProperty("result").EnumerateArray().Select(name => name.GetString()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenARoleMayNotWriteMetadata_ThenSetOrderIsRefused(bool deniesMetadataWrites)
    {
        // Arrange
        WriteFile("Logs/info.md", "# Info");
        WriteFile("Logs/debug.md", "# Debug");
        var role = new AuthorizationRole
        {
            Name = "NoMetadataWrites",
            Includes = [BuiltInRoles.OperatorName],
            Deny = deniesMetadataWrites ? [new PermissionRule { Tags = [MemberTags.Metadata], Actions = [PermissionAction.Write] }] : []
        };
        var (tools, _) = await CreateToolsAsync(createAccessPolicy: root => TestAccessPolicies.Create(role.Name, root, role));

        // Act
        var result = await CallAsync(tools["invoke_operation"], new { path = "/Storage/Logs", method = "SetOrder", parameters = new { names = new[] { "info.md" } } });
        var order = await CallAsync(tools["invoke_query"], new { path = "/Storage/Logs", method = "GetOrder" });

        // Assert
        if (deniesMetadataWrites)
        {
            Assert.Equal("The order of the children is not writable, as the metadata of the folder is not.", result.GetProperty("error").GetString());
            Assert.Equal(["debug.md", "info.md"], order.GetProperty("result").EnumerateArray().Select(name => name.GetString()));
            Assert.False(File.Exists(Path.Combine(_directory.FullName, "Logs", ".metadata.json")));
        }
        else
        {
            Assert.True(result.GetProperty("success").GetBoolean());
            Assert.Equal(["info.md", "debug.md"], order.GetProperty("result").EnumerateArray().Select(name => name.GetString()));
        }
    }

    [Fact]
    public async Task WhenAFolderHasAnAgentOrAHiddenBranch_ThenGetOrderLeavesThemOut()
    {
        // Arrange
        WriteFile("Docs/Pump.json", """{ "speed": 1 }""");
        WriteFile("Secret/Valve.json", """{ "speed": 3 }""");
        WriteFile("Agent.json", $$"""{ "$type": "{{typeof(ClaudeCliAgent).FullName}}" }""");
        var (tools, storage) = await CreateToolsAsync(createAccessPolicy: root => TestAccessPolicies.Create(HiddenSecretRole.Name, root, HiddenSecretRole));

        // Act
        var result = await CallAsync(tools["invoke_query"], new { path = "/Storage", method = "GetOrder" });

        // Assert
        Assert.IsType<ClaudeCliAgent>(storage.Children["Agent"]);
        Assert.Equal(["Agent", "Docs", "Secret"], storage.GetOrder(UnrestrictedPermissions.Instance).Order(StringComparer.Ordinal));
        Assert.Equal(["Docs"], result.GetProperty("result").EnumerateArray().Select(name => name.GetString()));
    }

    [Fact]
    public async Task WhenTheOrderOfAFolderNamesAnAgentOrAHiddenBranch_ThenItsMetadataLeavesThemOut()
    {
        // Arrange
        WriteFile("Docs/Pump.json", """{ "speed": 1 }""");
        WriteFile("Secret/Valve.json", """{ "speed": 3 }""");
        WriteFile("Agent.json", $$"""{ "$type": "{{typeof(ClaudeCliAgent).FullName}}" }""");
        WriteFile(".metadata.json", """{ "navTitle": "Root", "order": ["Secret", "Agent", "Docs"] }""");
        var (tools, storage) = await CreateToolsAsync(createAccessPolicy: root => TestAccessPolicies.Create(HiddenSecretRole.Name, root, HiddenSecretRole));

        // Act
        var metadata = await CallAsync(tools["get_property"], new { path = "/Storage/HomeBlaze:Metadata" });
        var browseResult = await CallAsync(tools["browse"], new { path = "/Storage", depth = 0, includeProperties = true, format = "json" });

        // Assert
        Assert.Equal(["Secret", "Agent", "Docs"], storage.GetMetadata()![MetadataKeys.Order].EnumerateArray().Select(name => name.GetString()));
        Assert.Equal("Root", metadata.GetProperty("value").GetProperty("navTitle").GetString());
        Assert.Equal(["Docs"], metadata.GetProperty("value").GetProperty("order").EnumerateArray().Select(name => name.GetString()));
        var browsedMetadata = browseResult.GetProperty("result").GetProperty("properties").GetProperty("HomeBlaze:Metadata").GetProperty("value");
        Assert.Equal(["Docs"], browsedMetadata.GetProperty("order").EnumerateArray().Select(name => name.GetString()));
    }

    [Fact]
    public async Task WhenAPageExpressionShowsTheMetadataOfAFolder_ThenItsOrderLeavesOutAnAgentAndAHiddenBranch()
    {
        // Arrange
        WriteFile("Docs/Pump.json", """{ "speed": 1 }""");
        WriteFile("Secret/Valve.json", """{ "speed": 3 }""");
        WriteFile("Agent.json", $$"""{ "$type": "{{typeof(ClaudeCliAgent).FullName}}" }""");
        WriteFile(".metadata.json", """{ "order": ["Secret", "Agent", "Docs"] }""");
        WriteFile("Probe.md", "Order: {{ /Storage/HomeBlaze:Metadata }}");
        var (tools, storage) = await CreateToolsAsync(createAccessPolicy: root => TestAccessPolicies.Create(HiddenSecretRole.Name, root, HiddenSecretRole));

        // Act
        var result = await CallAsync(tools["invoke_query"], new { path = "/Storage/Probe.md", method = "ReadEvaluatedContent" });

        // Assert
        var unfiltered = ((MarkdownFile)storage.Children["Probe.md"]).ReadEvaluatedContent(UnrestrictedPermissions.Instance);
        Assert.Contains("Secret", unfiltered);
        var evaluated = result.GetProperty("result").GetString();
        Assert.Contains("Docs", evaluated);
        Assert.DoesNotContain("Secret", evaluated);
        Assert.DoesNotContain("Agent", evaluated);
    }

    [Fact]
    public async Task WhenTheChildOrderOfAFolderNamesAnAgentOrAHiddenBranch_ThenTheToolsDoNotNameThem()
    {
        // Arrange
        WriteFile("Docs/Pump.json", """{ "speed": 1 }""");
        WriteFile("Secret/Valve.json", """{ "speed": 3 }""");
        WriteFile("Agent.json", $$"""{ "$type": "{{typeof(ClaudeCliAgent).FullName}}" }""");
        WriteFile(".metadata.json", """{ "order": ["Secret", "Agent", "Docs"] }""");
        var (tools, storage, configuration) = await CreateToolsWithConfigurationAsync(
            root => TestAccessPolicies.Create(HiddenSecretRole.Name, root, HiddenSecretRole));
        var childOrder = storage.TryGetRegisteredSubject()!.TryGetProperty(nameof(FluentStorageContainer.ChildOrder))!;

        // Act
        var property = await CallAsync(tools["get_property"], new { path = "/Storage/ChildOrder" });
        var browseResult = await CallAsync(tools["browse"], new { path = "/Storage", depth = 0, includeProperties = true, format = "json" });
        var transformed = configuration.ApplyValueTransformations(childOrder, childOrder.GetValue());

        // Assert
        Assert.Equal(["Secret", "Agent", "Docs"], storage.ChildOrder.ToArray());
        Assert.True(property.TryGetProperty("error", out _));
        Assert.False(property.TryGetProperty("value", out _));
        Assert.False(browseResult.GetProperty("result").GetProperty("properties").TryGetProperty(nameof(FluentStorageContainer.ChildOrder), out _));
        Assert.Equal(["Docs"], Assert.IsType<ImmutableArray<string>>(transformed).ToArray());
    }

    [Fact]
    public async Task WhenAPageExpressionShowsTheChildOrderOfAFolder_ThenItLeavesOutAnAgentAndAHiddenBranch()
    {
        // Arrange
        WriteFile("Docs/Readme.md", "# Readme");
        WriteFile("Docs/Agent.json", $$"""{ "$type": "{{typeof(ClaudeCliAgent).FullName}}" }""");
        WriteFile("Docs/.metadata.json", """{ "order": ["Agent", "Readme.md"] }""");
        WriteFile("Secret/Valve.json", """{ "speed": 3 }""");
        WriteFile("Agent.json", $$"""{ "$type": "{{typeof(ClaudeCliAgent).FullName}}" }""");
        WriteFile(".metadata.json", """{ "order": ["Secret", "Agent", "Docs"] }""");
        WriteFile("Probe.md", "Root: [{{ /Storage/ChildOrder }}] Docs: [{{ /Storage/Docs/ChildOrder }}]");
        var (tools, storage) = await CreateToolsAsync(createAccessPolicy: root => TestAccessPolicies.Create(HiddenSecretRole.Name, root, HiddenSecretRole));

        // Act
        var result = await CallAsync(tools["invoke_query"], new { path = "/Storage/Probe.md", method = "ReadEvaluatedContent" });

        // Assert
        Assert.Equal(["Secret", "Agent", "Docs"], storage.ChildOrder.ToArray());
        Assert.Equal(["Agent", "Readme.md"], ((VirtualFolder)storage.Children["Docs"]).ChildOrder.ToArray());
        Assert.Equal("Root: [Docs] Docs: [Readme.md]", result.GetProperty("result").GetString());
    }

    [Theory]
    [InlineData("Secret", false)]
    [InlineData("Agent", false)]
    [InlineData("Docs", true)]
    public async Task WhenSearchMetadataLooksForAChildInTheOrderOfAFolder_ThenOnlyAListedChildMatches(string name, bool matches)
    {
        // Arrange
        WriteFile("Docs/Pump.json", """{ "speed": 1 }""");
        WriteFile("Secret/Valve.json", """{ "speed": 3 }""");
        WriteFile("Agent.json", $$"""{ "$type": "{{typeof(ClaudeCliAgent).FullName}}" }""");
        WriteFile(".metadata.json", """{ "order": ["Secret", "Agent", "Docs"] }""");
        var (tools, storage) = await CreateToolsAsync(createAccessPolicy: root => TestAccessPolicies.Create(HiddenSecretRole.Name, root, HiddenSecretRole));

        // Act
        var result = await CallAsync(tools["invoke_query"], new { path = "/Storage", method = "SearchMetadata", parameters = new { key = "order", value = name } });

        // Assert
        Assert.Single(storage.SearchMetadata(null, "order", name, null, UnrestrictedPermissions.Instance));
        Assert.Equal(matches ? ["|"] : [], GetMatches(result));
    }

    [Theory]
    [InlineData("Secret")]
    [InlineData("Missing")]
    public async Task WhenAnOrderNamesAHiddenChild_ThenItIsRefusedAsAnUnknownName(string name)
    {
        // Arrange
        WriteFile("Docs/Pump.json", """{ "speed": 1 }""");
        WriteFile("Secret/Valve.json", """{ "speed": 3 }""");
        var (tools, _) = await CreateToolsAsync(createAccessPolicy: root => TestAccessPolicies.Create(HiddenSecretRole.Name, root, HiddenSecretRole));
        var expectedError = $"Names that are not children of the folder: '{name}'. Its children: 'Docs'.";

        // Act
        var setOrder = await CallAsync(tools["invoke_operation"], new { path = "/Storage", method = "SetOrder", parameters = new { names = new[] { name } } });
        var setMetadata = await CallAsync(tools["invoke_operation"], new
        {
            path = "/Storage", method = "SetMetadata", parameters = new { path = "", values = new { order = new[] { name } } }
        });

        // Assert
        Assert.Equal(expectedError, setOrder.GetProperty("error").GetString());
        Assert.Equal(expectedError, setMetadata.GetProperty("error").GetString());
        Assert.False(File.Exists(Path.Combine(_directory.FullName, ".metadata.json")));
    }

    private static readonly AuthorizationRole NoFolderMetadataRole = new()
    {
        Name = "no-folder-metadata",
        Includes = [BuiltInRoles.OperatorName],
        Deny = [new PermissionRule { Types = [typeof(VirtualFolder).FullName!], Tags = [MemberTags.Metadata], Actions = [PermissionAction.Write] }]
    };

    [Fact]
    public async Task WhenAPersonWhoseRoleDeniesFolderMetadataCallsTheOperationsByPath_ThenTheyRefuseAndWriteNothing()
    {
        // Arrange
        WriteFile("Docs/Pump.json", """{ "speed": 1 }""");
        var (_, storage) = await CreateToolsAsync();
        var permissions = PolicyTestPermissions.ForPerson(NoFolderMetadataRole.Name, GetRoot(storage), NoFolderMetadataRole);
        var docs = Assert.IsType<VirtualFolder>(storage.Children["Docs"]);

        // Act
        var setMetadata = await InvokeAsync(permissions, storage, FluentStorageContainer.SetMetadataMethodName, ["Docs", null, JsonElement.Parse("""{ "title": "Documentation" }""")]);
        var setOrder = await InvokeAsync(permissions, docs, "SetOrder", [new[] { "Pump.json" }]);

        // Assert
        Assert.True(permissions.CanInvoke(storage.TryGetRegisteredSubject()!.TryGetProperty(FluentStorageContainer.SetMetadataMethodName)!));
        Assert.Equal("Metadata of 'Docs' is not writable.", setMetadata.Exception?.Message);
        Assert.Equal("The order of the children is not writable, as the metadata of the folder is not.", setOrder.Exception?.Message);
        Assert.Equal("Docs", docs.Title);
        Assert.False(File.Exists(Path.Combine(_directory.FullName, "Docs", ".metadata.json")));
    }

    [Fact]
    public async Task WhenAPersonTargetsASubjectTheyAreNotShown_ThenSetMetadataRefusesItAsMissing()
    {
        // Arrange
        WriteFile("Secret/Valve.json", """{ "speed": 3 }""");
        var (_, storage) = await CreateToolsAsync();
        var permissions = PolicyTestPermissions.ForPerson(HiddenSecretRole.Name, GetRoot(storage), HiddenSecretRole);

        // Act
        var result = await InvokeAsync(permissions, storage, FluentStorageContainer.SetMetadataMethodName, ["Secret/Valve.json", null, JsonElement.Parse("""{ "navTitle": "Valve" }""")]);

        // Assert
        Assert.Equal("No subject at 'Secret/Valve.json' in this storage.", result.Exception?.Message);
        Assert.False(File.Exists(Path.Combine(_directory.FullName, "Secret", "Valve.json.metadata.json")));
    }

    [Fact]
    public async Task WhenAPersonOrdersAFolderByAChildTheyAreNotShown_ThenSetOrderAndTheOrderOfSetMetadataAreRefused()
    {
        // Arrange
        WriteFile("Docs/Pump.json", """{ "speed": 1 }""");
        WriteFile("Secret/Valve.json", """{ "speed": 3 }""");
        var (_, storage) = await CreateToolsAsync();
        var permissions = PolicyTestPermissions.ForPerson(HiddenSecretRole.Name, GetRoot(storage), HiddenSecretRole);
        const string expected = "Names that are not children of the folder: 'Secret'. Its children: 'Docs'.";

        // Act
        var setOrder = await InvokeAsync(permissions, storage, "SetOrder", [new[] { "Secret", "Docs" }]);
        var setMetadata = await InvokeAsync(permissions, storage, FluentStorageContainer.SetMetadataMethodName, ["", null, JsonElement.Parse("""{ "order": ["Secret", "Docs"] }""")]);

        // Assert
        Assert.Equal(expected, setOrder.Exception?.Message);
        Assert.Equal(expected, setMetadata.Exception?.Message);
        Assert.False(File.Exists(Path.Combine(_directory.FullName, ".metadata.json")));
    }

    [Fact]
    public async Task WhenAnOperatorPersonCallsTheOperationsOnMetadataTheyMayWrite_ThenTheyWrite()
    {
        // Arrange
        WriteFile("Docs/Pump.json", """{ "speed": 1 }""");
        WriteFile("Secret/Valve.json", """{ "speed": 3 }""");
        var (_, storage) = await CreateToolsAsync();
        var permissions = PolicyTestPermissions.ForPerson(BuiltInRoles.OperatorName, GetRoot(storage));
        var docs = Assert.IsType<VirtualFolder>(storage.Children["Docs"]);

        // Act
        var setMetadata = await InvokeAsync(permissions, storage, FluentStorageContainer.SetMetadataMethodName, ["Docs", null, JsonElement.Parse("""{ "title": "Documentation" }""")]);
        var setOrder = await InvokeAsync(permissions, storage, "SetOrder", [new[] { "Secret", "Docs" }]);

        // Assert
        Assert.Equal(PermittedOperationOutcome.Completed, setMetadata.Outcome);
        Assert.Equal(PermittedOperationOutcome.Completed, setOrder.Outcome);
        Assert.Equal("Documentation", docs.Title);
        Assert.Equal(["Secret", "Docs"], ChildOrdering.GetShownNames(storage));
    }

    // Runs the operation as a person does through a button or a typed path: the services give the person's permissions.
    private static Task<PermittedOperationResult> InvokeAsync(IUserPermissions permissions, IInterceptorSubject subject, string methodName, object?[] parameters) =>
        permissions.TryInvokeAsync(subject, methodName, parameters, new PermissionServices(permissions), CancellationToken.None);

    private static IInterceptorSubject GetRoot(FluentStorageContainer storage) =>
        storage.TryGetRegisteredSubject()!.Parents[0].Property.Parent.Subject;

    private sealed class PermissionServices(IUserPermissions permissions) : IServiceProvider
    {
        public object? GetService(Type serviceType) => serviceType == typeof(IUserPermissions) ? permissions : null;
    }

    private static readonly AuthorizationRole HiddenSecretRole = new()
    {
        Name = "NoSecret",
        Includes = [BuiltInRoles.OperatorName],
        Deny = [new PermissionRule { Paths = ["Storage/Secret/**"], Actions = [PermissionAction.Read] }]
    };

    [Fact]
    public async Task WhenAWriteIsRefused_ThenTheAgentIsToldWhy()
    {
        // Arrange
        WriteFile("Docs/Readme.md", "# Readme");
        WriteFile("Docs/.metadata.json", "not json");
        var (tools, _) = await CreateToolsAsync();

        // Act
        var unreadable = await CallAsync(tools["invoke_operation"], new
        {
            path = "/Storage", method = "SetMetadata", parameters = new { path = "Docs", values = new { title = "Docs" } }
        });
        var unknownPath = await CallAsync(tools["invoke_operation"], new
        {
            path = "/Storage", method = "SetMetadata", parameters = new { path = "Gone", values = new { title = "Docs" } }
        });
        var unknownName = await CallAsync(tools["invoke_operation"], new
        {
            path = "/Storage", method = "SetOrder", parameters = new { names = new[] { "gone.md" } }
        });

        // Assert
        Assert.Contains("could not be read", unreadable.GetProperty("error").GetString());
        Assert.Contains("No subject at 'Gone'", unknownPath.GetProperty("error").GetString());
        Assert.Contains("'gone.md'", unknownName.GetProperty("error").GetString());
        Assert.Equal("not json", await File.ReadAllTextAsync(Path.Combine(_directory.FullName, "Docs", ".metadata.json")));
    }

    [Theory]
    [InlineData("Docs/Pump.json", "Secret", "The subject has no property 'Secret'.")]
    [InlineData("Docs/Pump.json", "Missing", "The subject has no property 'Missing'.")]
    [InlineData("Docs", "Secret", FolderPropertyMessage)]
    [InlineData("Docs", "Missing", FolderPropertyMessage)]
    [InlineData("Docs/Readme.md", "Secret", NoMetadataMessage)]
    [InlineData("Docs/Readme.md", "Missing", NoMetadataMessage)]
    public async Task WhenAnAgentSetsTheMetadataOfAPropertyHiddenFromAgents_ThenItIsRefusedAsAMissingOne(
        string path, string property, string expectedError)
    {
        // Arrange
        WriteFile("Docs/Pump.json", """{ "speed": 1 }""");
        WriteFile("Docs/Readme.md", "# Readme");
        var (tools, storage) = await CreateToolsAsync(isAgent: true);
        var folder = (VirtualFolder)storage.Children["Docs"];
        var target = path == "Docs" ? folder : folder.Children[Path.GetFileName(path)];
        target.TryGetRegisteredSubject()!.AddProperty("Secret", typeof(int), _ => 1, null);

        // Act
        var result = await CallAsync(tools["invoke_operation"], new
        {
            path = "/Storage", method = "SetMetadata", parameters = new { path, property, values = new { comment = "x" } }
        });

        // Assert
        Assert.Equal(expectedError, result.GetProperty("error").GetString());
    }

    [Fact]
    public async Task WhenSetMetadataHasNoPathOrNoJsonObject_ThenTheCallerIsToldWhy()
    {
        // Arrange
        WriteFile("Docs/Readme.md", "# Readme");
        var (tools, storage) = await CreateToolsAsync();

        // Act
        var nullPath = await CallAsync(tools["invoke_operation"], new
        {
            path = "/Storage", method = "SetMetadata", parameters = new { path = (string?)null, values = new { title = "Docs" } }
        });
        var noObject = await CallAsync(tools["invoke_operation"], new
        {
            path = "/Storage", method = "SetMetadata", parameters = new { path = "Docs", values = new[] { "Docs" } }
        });
        var noValues = await Assert.ThrowsAsync<ArgumentException>(() => storage.SetMetadataAsync("Docs", null, default, UnrestrictedPermissions.Instance, CancellationToken.None));

        // Assert
        Assert.Equal("path must be a string: the path of the subject below this storage, empty for the storage itself.", nullPath.GetProperty("error").GetString());
        Assert.Equal("values must be a JSON object, for example {\"navTitle\": \"Hall light\"}.", noObject.GetProperty("error").GetString());
        Assert.Equal("values must be a JSON object, for example {\"navTitle\": \"Hall light\"}.", noValues.Message);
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

    [Fact]
    public async Task WhenMetadataIsSearched_ThenTheMatchesAreReturnedAsSetMetadataTakesThem()
    {
        // Arrange
        WriteFile("Docs/Pump.json", """{ "speed": 1 }""");
        WriteFile("Docs/Pump.metadata.json", """{ "tags": ["floor-2"], "$properties": { "FileSize": { "notes": "Shrinks." } } }""");
        WriteFile("Docs/Fan.json", """{ "speed": 2 }""");
        WriteFile("Docs/Fan.metadata.json", """{ "$properties": { "FileSize": { "notes": "Grows." } } }""");
        var (tools, _) = await CreateToolsAsync();

        // Act
        var result = await CallAsync(tools["invoke_query"], new
        {
            path = "/Storage", method = "SearchMetadata", parameters = new { key = "notes", value = "Grows.", path = "Docs" }
        });

        // Assert
        Assert.Equal(["Docs/Fan.json|FileSize"], GetMatches(result));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenMetadataIsSearchedThroughTheTools_ThenTheSubjectsAndPropertiesHiddenFromTheToolsAreLeftOut(bool isAgent)
    {
        // Arrange
        WriteFile("Docs/Pump.json", """{ "speed": 1 }""");
        WriteFile("Docs/Pump.metadata.json", """{ "tags": ["floor-2"] }""");
        WriteFile("Docs/Hidden.json", $$"""{ "$type": "{{typeof(NonBrowsableDevice).FullName}}" }""");
        WriteFile("Docs/Hidden.metadata.json", """{ "tags": ["floor-2"] }""");
        WriteFile("Docs/Device.json", $$"""{ "$type": "{{typeof(MetadataSearchTestDevice).FullName}}" }""");
        WriteFile("Docs/Device.metadata.json", """{ "tags": ["floor-2"], "$properties": { "Host": { "tags": ["floor-2"] } } }""");
        var (tools, _) = await CreateToolsAsync(isAgent);

        // Act
        var result = await CallAsync(tools["invoke_query"], new { path = "/Storage", method = "SearchMetadata", parameters = new { tag = "floor-2" } });

        // Assert
        Assert.Equal(["Docs/Device|", "Docs/Pump.json|"], GetMatches(result));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenMetadataBelongsToAConfigurationProperty_ThenSearchMetadataLeavesItOutAndSetMetadataRefusesIt(bool isAgent)
    {
        // Arrange
        WriteFile("Docs/Device.json", $$"""{ "$type": "{{typeof(MetadataSearchTestDevice).FullName}}" }""");
        WriteFile("Docs/Device.metadata.json", """{ "$properties": { "Host": { "tags": ["floor-2"] } } }""");
        var (tools, _) = await CreateToolsAsync(isAgent);

        // Act
        var search = await CallAsync(tools["invoke_query"], new { path = "/Storage", method = "SearchMetadata", parameters = new { tag = "floor-2" } });
        var set = await CallAsync(tools["invoke_operation"], new
        {
            path = "/Storage", method = "SetMetadata", parameters = new { path = "Docs/Device", property = "Host", values = new { comment = "x" } }
        });

        // Assert
        Assert.Empty(GetMatches(search));
        Assert.Equal("The subject has no property 'Host'.", set.GetProperty("error").GetString());
    }

    [Theory]
    [InlineData("Docs/Device/Host@HomeBlaze:Metadata")]
    [InlineData("Docs/Hidden/HomeBlaze:Metadata")]
    public async Task WhenAPageExpressionShowsMetadataTheToolsDoNotList_ThenItRendersEmpty(string path)
    {
        // Arrange
        WriteFile("Docs/Device.json", $$"""{ "$type": "{{typeof(MetadataSearchTestDevice).FullName}}" }""");
        WriteFile("Docs/Device.metadata.json", """{ "$properties": { "Host": { "comment": "kitchen" } } }""");
        WriteFile("Docs/Hidden.json", $$"""{ "$type": "{{typeof(NonBrowsableDevice).FullName}}" }""");
        WriteFile("Docs/Hidden.metadata.json", """{ "comment": "kitchen" }""");
        WriteFile("Probe.md", $"Metadata: {{{{ /Storage/{path} }}}}");
        var (tools, storage) = await CreateToolsAsync();

        // Act
        var result = await CallAsync(tools["invoke_query"], new { path = "/Storage/Probe.md", method = "ReadEvaluatedContent" });

        // Assert
        var unfiltered = ((MarkdownFile)storage.Children["Probe.md"]).ReadEvaluatedContent(UnrestrictedPermissions.Instance);
        Assert.Contains("kitchen", unfiltered);
        Assert.DoesNotContain("kitchen", result.GetProperty("result").GetString());
    }

    [Fact]
    public async Task WhenARoleHidesABranchOrTheMetadataOfASubject_ThenSearchMetadataLeavesThemOut()
    {
        // Arrange
        WriteFile("Docs/Pump.json", """{ "speed": 1 }""");
        WriteFile("Docs/Pump.metadata.json", """{ "tags": ["floor-2"], "$properties": { "FileSize": { "tags": ["floor-2"] } } }""");
        WriteFile("Docs/Fan.json", """{ "speed": 2 }""");
        WriteFile("Docs/Fan.metadata.json", """{ "tags": ["floor-2"], "$properties": { "FileSize": { "tags": ["floor-2"] } } }""");
        WriteFile("Secret/Valve.json", """{ "speed": 3 }""");
        WriteFile("Secret/Valve.metadata.json", """{ "tags": ["floor-2"] }""");
        WriteFile(".metadata.json", """{ "tags": ["floor-2"] }""");
        var role = new AuthorizationRole
        {
            Name = "Restricted",
            Includes = [BuiltInRoles.ReaderName],
            Deny =
            [
                new PermissionRule { Paths = ["Storage/Secret/**"], Actions = [PermissionAction.Read] },
                new PermissionRule { Paths = ["Storage/Docs/Fan.json/*"], Tags = [MemberTags.Metadata], Actions = [PermissionAction.Read] }
            ]
        };
        var (tools, _) = await CreateToolsAsync(createAccessPolicy: root => TestAccessPolicies.Create(role.Name, root, role));

        // Act
        var result = await CallAsync(tools["invoke_query"], new { path = "/Storage", method = "SearchMetadata", parameters = new { tag = "floor-2" } });

        // Assert
        Assert.Equal(["|", "Docs/Pump.json|", "Docs/Pump.json|FileSize"], GetMatches(result));
    }

    [Fact]
    public async Task WhenARoleHidesTheMetadataOfAFolder_ThenSearchMetadataLeavesItOut()
    {
        // Arrange
        WriteFile("Docs/.metadata.json", """{ "tags": ["floor-2"] }""");
        WriteFile("Docs/Pump.json", """{ "speed": 1 }""");
        WriteFile("Docs/Pump.metadata.json", """{ "tags": ["floor-2"] }""");

        // The metadata path of the folder resolves to a key of its children once its metadata is hidden.
        var role = new AuthorizationRole
        {
            Name = "NoFolderMetadata",
            Includes = [BuiltInRoles.ReaderName],
            Deny = [new PermissionRule { Paths = ["Storage/Docs/*"], Tags = [MemberTags.Metadata], Actions = [PermissionAction.Read] }]
        };
        var (tools, _) = await CreateToolsAsync(createAccessPolicy: root => TestAccessPolicies.Create(role.Name, root, role));

        // Act
        var result = await CallAsync(tools["invoke_query"], new { path = "/Storage", method = "SearchMetadata", parameters = new { tag = "floor-2" } });

        // Assert
        Assert.Equal(["Docs/Pump.json|"], GetMatches(result));
    }

    [Fact]
    public async Task WhenMoreThanAHundredSubjectsMatch_ThenTheFirstHundredAreReturned()
    {
        // Arrange
        for (var index = 0; index < 101; index++)
        {
            WriteFile($"Docs/Pump{index:000}.json", """{ "speed": 1 }""");
            WriteFile($"Docs/Pump{index:000}.metadata.json", """{ "tags": ["floor-2"] }""");
        }

        var (tools, _) = await CreateToolsAsync();

        // Act
        var result = await CallAsync(tools["invoke_query"], new { path = "/Storage", method = "SearchMetadata", parameters = new { tag = "floor-2" } });

        // Assert
        var matches = GetMatches(result);
        Assert.Equal(100, matches.Length);
        Assert.Equal("Docs/Pump000.json|", matches[0]);
        Assert.Equal("Docs/Pump099.json|", matches[^1]);
    }

    private static string[] GetMatches(JsonElement result)
        => [.. result.GetProperty("result").EnumerateArray().Select(match =>
            $"{match.GetProperty("path").GetString()}|{(match.TryGetProperty("property", out var property) ? property.GetString() : null)}")];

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
        typeProvider.AddAssembly(typeof(ClaudeCliAgent).Assembly);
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
        var configuration = HomeBlazeMcpConfigurationFactory.Create(serviceProvider, () => root, createAccessPolicy(root));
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
