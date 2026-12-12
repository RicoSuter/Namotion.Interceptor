using System.Text.Json;
using HomeBlaze.Abstractions.Metadata;
using HomeBlaze.AI.Mcp;
using HomeBlaze.Authorization;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Mcp;
using Namotion.Interceptor.Mcp.Abstractions;
using Namotion.Interceptor.Mcp.Tools;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Xunit;

namespace HomeBlaze.AI.Tests.Mcp;

public class HomeBlazeMcpMethodAccessTests
{
    private const string OperationName = "Restart";
    private const string QueryName = "GetStatus";
    private const string ConfirmedOperationName = "Unlock";
    private const string UnfilteredQueryName = "GetLogs";

    [Fact]
    public async Task WhenAReaderInvokesAnOperation_ThenItIsRefusedWithoutInvoking()
    {
        // Arrange
        var graph = CreateGraph(root => TestAccessPolicies.Create(BuiltInRoles.ReaderName, root));

        // Act
        var result = await CallAsync(graph.Tools[HomeBlazeMcpToolProvider.InvokeOperationToolName], new { path = "", method = OperationName });

        // Assert
        Assert.Equal("Operation 'Restart' is not permitted. The access policy does not allow it.", result.GetProperty("error").GetString());
        Assert.Equal(0, graph.Invocations[OperationName]);
    }

    [Fact]
    public async Task WhenAReaderInvokesAQuery_ThenItIsInvoked()
    {
        // Arrange
        var graph = CreateGraph(root => TestAccessPolicies.Create(BuiltInRoles.ReaderName, root));

        // Act
        var result = await CallAsync(graph.Tools[HomeBlazeMcpToolProvider.InvokeQueryToolName], new { path = "", method = QueryName });

        // Assert
        Assert.True(result.GetProperty("success").GetBoolean());
        Assert.Equal(1, graph.Invocations[QueryName]);
    }

    [Theory]
    [InlineData(BuiltInRoles.ReaderName, false)]
    [InlineData(BuiltInRoles.OperatorName, false)]
    [InlineData(BuiltInRoles.AgentName, false)]
    [InlineData(BuiltInRoles.EverythingName, true)]
    public async Task WhenABuiltInRoleInvokesAnUnfilteredQuery_ThenOnlyEverythingInvokesIt(string roleName, bool expected)
    {
        // Arrange
        var graph = CreateGraph(root => TestAccessPolicies.Create(roleName, root));

        // Act
        var result = await CallAsync(graph.Tools[HomeBlazeMcpToolProvider.InvokeQueryToolName], new { path = "", method = UnfilteredQueryName });

        // Assert
        if (expected)
        {
            Assert.True(result.GetProperty("success").GetBoolean());
        }
        else
        {
            Assert.Equal("Query 'GetLogs' is not permitted. The access policy does not allow it.", result.GetProperty("error").GetString());
        }

        Assert.Equal(expected ? 1 : 0, graph.Invocations[UnfilteredQueryName]);
    }

    [Fact]
    public async Task WhenARoleAllowsExecutingAnUnfilteredQueryByItsPath_ThenItIsInvoked()
    {
        // Arrange
        var role = new AuthorizationRole
        {
            Name = "log-reader",
            Includes = [BuiltInRoles.ReaderName],
            Allow = [new PermissionRule { Paths = ["**/" + UnfilteredQueryName], Actions = [AuthorizationActions.Execute] }]
        };
        var graph = CreateGraph(root => TestAccessPolicies.Create(role.Name, root, role));

        // Act
        var result = await CallAsync(graph.Tools[HomeBlazeMcpToolProvider.InvokeQueryToolName], new { path = "", method = UnfilteredQueryName });

        // Assert
        Assert.True(result.GetProperty("success").GetBoolean());
        Assert.Equal(1, graph.Invocations[UnfilteredQueryName]);
    }

    [Fact]
    public async Task WhenAnOperatorInvokesAnOperation_ThenItIsInvoked()
    {
        // Arrange
        var graph = CreateGraph(TestAccessPolicies.Operator);

        // Act
        var result = await CallAsync(graph.Tools[HomeBlazeMcpToolProvider.InvokeOperationToolName], new { path = "", method = OperationName });

        // Assert
        Assert.True(result.GetProperty("success").GetBoolean());
        Assert.Equal(1, graph.Invocations[OperationName]);
    }

    [Fact]
    public async Task WhenARoleDeniesExecuteOnAQuery_ThenItIsRefusedWithTheQueryWordingWithoutInvoking()
    {
        // Arrange
        var role = new AuthorizationRole
        {
            Name = "no-status",
            Includes = [BuiltInRoles.ReaderName],
            Deny = [new PermissionRule { Paths = ["**/" + QueryName], Actions = [AuthorizationActions.Execute] }]
        };
        var graph = CreateGraph(root => TestAccessPolicies.Create(role.Name, root, role));

        // Act
        var result = await CallAsync(graph.Tools[HomeBlazeMcpToolProvider.InvokeQueryToolName], new { path = "", method = QueryName });

        // Assert
        Assert.Equal("Query 'GetStatus' is not permitted. The access policy does not allow it.", result.GetProperty("error").GetString());
        Assert.Equal(0, graph.Invocations[QueryName]);
    }

    [Fact]
    public async Task WhenARoleDeniesReadOnAMethod_ThenListMethodsAndMethodsLeaveItOutAndInvokingItIsNotFound()
    {
        // Arrange
        var role = new AuthorizationRole
        {
            Name = "no-restart",
            Includes = [BuiltInRoles.OperatorName],
            Deny = [new PermissionRule { Paths = ["**/" + OperationName], Actions = [PermissionAction.Read] }]
        };
        var graph = CreateGraph(root => TestAccessPolicies.Create(role.Name, root, role));

        // Act
        var listed = await CallAsync(graph.Tools["list_methods"], new { path = "" });
        var enrichments = graph.Configuration.SubjectEnrichers
            .SelectMany(enricher => enricher.GetSubjectEnrichments(graph.Room.TryGetRegisteredSubject()!))
            .ToDictionary(entry => entry.Key, entry => entry.Value);
        var invoked = await CallAsync(graph.Tools[HomeBlazeMcpToolProvider.InvokeOperationToolName], new { path = "", method = OperationName });

        // Assert
        Assert.Equal(
            [QueryName, ConfirmedOperationName, UnfilteredQueryName],
            listed.GetProperty("methods").EnumerateArray().Select(method => method.GetProperty("name").GetString()));
        Assert.Equal([QueryName, ConfirmedOperationName, UnfilteredQueryName], Assert.IsType<string[]>(enrichments["$methods"]));
        Assert.Equal("Method not found: Restart", invoked.GetProperty("error").GetString());
        Assert.Equal(0, graph.Invocations[OperationName]);
    }

    [Theory]
    [InlineData(BuiltInRoles.OperatorName)]
    [InlineData(BuiltInRoles.EverythingName)]
    public async Task WhenAnOperationRequiresConfirmation_ThenTheConfirmationRefusalIsReturnedWithoutInvoking(string roleName)
    {
        // Arrange
        var graph = CreateGraph(root => TestAccessPolicies.Create(roleName, root));

        // Act
        var result = await CallAsync(graph.Tools[HomeBlazeMcpToolProvider.InvokeOperationToolName], new { path = "", method = ConfirmedOperationName });

        // Assert
        Assert.Equal(
            "'Unlock' requires confirmation by a person and cannot be called through MCP; run it from the HomeBlaze UI.",
            result.GetProperty("error").GetString());
        Assert.Equal(0, graph.Invocations[ConfirmedOperationName]);
    }

    [Fact]
    public async Task WhenAnOperationThatRequiresConfirmationIsHidden_ThenItIsNotFound()
    {
        // Arrange
        var role = new AuthorizationRole
        {
            Name = "no-unlock",
            Includes = [BuiltInRoles.OperatorName],
            Deny = [new PermissionRule { Paths = ["**/" + ConfirmedOperationName], Actions = [PermissionAction.Read] }]
        };
        var graph = CreateGraph(root => TestAccessPolicies.Create(role.Name, root, role));

        // Act
        var result = await CallAsync(graph.Tools[HomeBlazeMcpToolProvider.InvokeOperationToolName], new { path = "", method = ConfirmedOperationName });

        // Assert
        Assert.Equal("Method not found: Unlock", result.GetProperty("error").GetString());
        Assert.Equal(0, graph.Invocations[ConfirmedOperationName]);
    }

    [Theory]
    [InlineData("list_methods")]
    [InlineData(HomeBlazeMcpToolProvider.InvokeQueryToolName)]
    [InlineData(HomeBlazeMcpToolProvider.InvokeOperationToolName)]
    public async Task WhenASubjectPathIsHidden_ThenTheMethodToolsAnswerNotFound(string toolName)
    {
        // Arrange
        var role = new AuthorizationRole
        {
            Name = "no-child",
            Includes = [BuiltInRoles.OperatorName],
            Deny = [new PermissionRule { Paths = ["**/" + nameof(TestThing.Child)], Actions = [PermissionAction.Read] }]
        };
        var graph = CreateGraph(root => TestAccessPolicies.Create(role.Name, root, role));
        var method = toolName == HomeBlazeMcpToolProvider.InvokeQueryToolName ? QueryName : OperationName;

        // Act
        var result = await CallAsync(graph.Tools[toolName], new { path = nameof(TestThing.Child), method });

        // Assert
        Assert.Equal("Subject not found.", result.GetProperty("error").GetString());
        Assert.Equal(0, graph.ChildInvocations);
    }

    private static Graph CreateGraph(Func<IInterceptorSubject, IMcpAccessPolicy> createAccessPolicy)
    {
        var (room, _) = HomeBlazeMcpToolProviderTests.CreateTestSetup();
        var invocations = new Dictionary<string, int> { [OperationName] = 0, [QueryName] = 0, [ConfirmedOperationName] = 0, [UnfilteredQueryName] = 0 };
        AddMethod(room.TryGetRegisteredSubject()!, OperationName, MethodKind.Operation, () => invocations[OperationName]++);
        AddMethod(room.TryGetRegisteredSubject()!, QueryName, MethodKind.Query, () => invocations[QueryName]++);
        AddMethod(
            room.TryGetRegisteredSubject()!, ConfirmedOperationName, MethodKind.Operation, () => invocations[ConfirmedOperationName]++,
            requiresConfirmation: true);
        AddMethod(
            room.TryGetRegisteredSubject()!, UnfilteredQueryName, MethodKind.Query, () => invocations[UnfilteredQueryName]++,
            isUnfiltered: true);

        var graph = new Graph(room, invocations);
        room.Child = new TestChildThing { ChildName = "Child" };
        AddMethod(room.Child.TryGetRegisteredSubject()!, OperationName, MethodKind.Operation, () => graph.ChildInvocations++);
        AddMethod(room.Child.TryGetRegisteredSubject()!, QueryName, MethodKind.Query, () => graph.ChildInvocations++);

        graph.Configuration = HomeBlazeMcpConfigurationFactory.Create(
            HomeBlazeMcpConfigurationFactoryTests.CreateServices(), () => room, createAccessPolicy(room));
        graph.Tools = new McpToolFactory(room, graph.Configuration).CreateTools().ToDictionary(tool => tool.Name);
        return graph;
    }

    private static void AddMethod(
        RegisteredSubject subject, string name, MethodKind kind, Action invoke, bool requiresConfirmation = false, bool isUnfiltered = false) =>
        subject.AddProperty<MethodMetadata>(name, _ => new MethodMetadata(_ =>
        {
            invoke();
            return null;
        })
        {
            Kind = kind,
            Title = name,
            PropertyName = name,
            RequiresConfirmation = requiresConfirmation,
            IsUnfiltered = isUnfiltered
        });

    private static async Task<JsonElement> CallAsync(McpToolInfo tool, object input) =>
        JsonSerializer.SerializeToElement(await tool.Handler(JsonSerializer.SerializeToElement(input), CancellationToken.None));

    private sealed class Graph(TestThing room, Dictionary<string, int> invocations)
    {
        public TestThing Room { get; } = room;

        public Dictionary<string, int> Invocations { get; } = invocations;

        public int ChildInvocations { get; set; }

        public McpServerConfiguration Configuration { get; set; } = null!;

        public Dictionary<string, McpToolInfo> Tools { get; set; } = null!;
    }
}
