using System.Collections.Immutable;
using System.Text.Json;
using HomeBlaze.Abstractions;
using HomeBlaze.AI.Agents;
using HomeBlaze.Authentication.Blazor.Tests.Permissions.TestGraph;
using HomeBlaze.Authorization;
using HomeBlaze.Components.Metadata;
using HomeBlaze.Services.Metadata;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Testing;
using Xunit;

namespace HomeBlaze.Authentication.Blazor.Tests.Permissions;

/// <summary>Whether a person may write metadata, before and after its first write adds the member that holds it.</summary>
public class MetadataWritePermissionsTests
{
    private const string PropertyName = nameof(PermissionsTestDevice.Temperature);

    private const string PropertyMetadataName = PropertyName + "@" + KnownAttributes.Metadata;

    // Writes the members of agents, which carry the opt-in tag agent-chat, and so their metadata.
    private static readonly AuthorizationRole AgentChatWriterRole = new()
    {
        Name = "agent-chat-writer",
        Allow = [new PermissionRule { Tags = [MemberTags.AgentChat], Actions = [PermissionAction.Read, PermissionAction.Write] }]
    };

    // A rule, and whether it matches the metadata of the subject and that of the property.
    public static TheoryData<PermissionRule, bool, bool> Rules => new()
    {
        { new PermissionRule { Paths = ["**/" + KnownAttributes.Metadata], Actions = [PermissionAction.Write] }, true, false },
        { new PermissionRule { Paths = ["**/" + PropertyMetadataName], Actions = [PermissionAction.Write] }, false, true },
        { new PermissionRule { Tags = [MemberTags.Metadata], Actions = [PermissionAction.Write] }, true, true },
        { new PermissionRule { Tags = [MemberTags.Attribute], Actions = [PermissionAction.Write] }, false, true },
        { new PermissionRule { Types = [typeof(PermissionsTestDevice).FullName!], Actions = [PermissionAction.Write] }, true, true },
        { new PermissionRule { Paths = ["Device/" + KnownAttributes.Metadata], Actions = [PermissionAction.Write] }, true, false },
        { new PermissionRule { Paths = ["Device/" + PropertyMetadataName], Actions = [PermissionAction.Write] }, false, true },
        { new PermissionRule { Paths = ["Storage/**"], Actions = [PermissionAction.Write] }, false, false },
        { new PermissionRule { Tags = [MemberTags.Metadata], Actions = [PermissionAction.Read] }, false, false }
    };

    [Theory]
    [MemberData(nameof(Rules))]
    public async Task WhenARoleAllowsWriting_ThenMetadataIsDecidedBeforeItsFirstWriteAsAfter(PermissionRule rule, bool matchesSubject, bool matchesProperty)
    {
        // Arrange: reader lets the person read the device, whose metadata is written only where it is readable
        var role = new AuthorizationRole { Name = "writer", Includes = [BuiltInRoles.ReaderName], Allow = [rule] };
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: [role.Name], customRoles: [role]);

        // Act & Assert
        AssertSameDecisionsBeforeAndAfterTheFirstWrite(graph, graph.Device, matchesSubject, matchesProperty);
    }

    [Theory]
    [MemberData(nameof(Rules))]
    public async Task WhenARoleDeniesWriting_ThenMetadataIsDecidedBeforeItsFirstWriteAsAfter(PermissionRule rule, bool matchesSubject, bool matchesProperty)
    {
        // Arrange: every write needs read, so the rule that denies reading all metadata denies writing it as well
        var role = new AuthorizationRole { Name = "limited", Includes = [BuiltInRoles.OperatorName], Deny = [rule] };
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: [role.Name], customRoles: [role]);
        var deniesRead = rule.Actions.Contains(PermissionAction.Read);

        // Act & Assert
        AssertSameDecisionsBeforeAndAfterTheFirstWrite(graph, graph.Device, !matchesSubject && !deniesRead, !matchesProperty && !deniesRead);
    }

    [Fact]
    public async Task WhenTheMetadataOfAnAgentIsChecked_ThenOnlyAPersonWhoseRoleNamesAgentChatWritesItBeforeItsFirstWriteAsAfter()
    {
        // Arrange
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: [BuiltInRoles.OperatorName], customRoles: [AgentChatWriterRole]);
        await using var agentChatGraph = await PermissionsTestGraph.CreateAsync(
            roles: [BuiltInRoles.OperatorName, AgentChatWriterRole.Name], customRoles: [AgentChatWriterRole]);
        var agent = AddAgent(graph);
        var agentChatAgent = AddAgent(agentChatGraph);

        // Act & Assert
        AssertSameDecisionsBeforeAndAfterTheFirstWrite(graph, agent, false, false, nameof(LlmAgent.LastAnalysis));
        AssertSameDecisionsBeforeAndAfterTheFirstWrite(agentChatGraph, agentChatAgent, true, true, nameof(LlmAgent.LastAnalysis));
    }

    [Theory]
    [InlineData("Missing")]
    [InlineData(KnownAttributes.Metadata)]
    [InlineData(PropertyMetadataName)]
    public async Task WhenThePropertyCannotHaveMetadata_ThenEvenAFullAdministratorCannotWriteIt(string propertyName)
    {
        // Arrange
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: [], isAdministrator: true);
        var device = graph.Device.TryGetRegisteredSubject()!;
        MetadataValues.Set(device, PropertyName, ImmutableDictionary<string, JsonElement>.Empty);

        // Act
        var canWrite = graph.Permissions.CanWriteMetadata(device, propertyName);

        // Assert
        Assert.False(canWrite);
        Assert.True(graph.Permissions.CanWriteMetadata(device, PropertyName));
    }

    [Fact]
    public async Task WhenTheViewerIsNotSignedIn_ThenTheyCannotWriteMetadata()
    {
        // Arrange
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: null);

        // Act & Assert
        AssertSameDecisionsBeforeAndAfterTheFirstWrite(graph, graph.Device, false, false);
    }

    [Fact]
    public async Task WhenTheMetadataOfASubjectIsChecked_ThenTheCheckAllocatesNothing()
    {
        // Arrange
        var role = new AuthorizationRole
        {
            Name = "limited",
            Includes = [BuiltInRoles.OperatorName],
            Deny = [new PermissionRule { Paths = ["**/Other"], Actions = [PermissionAction.Write] }]
        };
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: [role.Name], customRoles: [role]);
        IInterceptorSubject device = graph.Device;
        var canWrite = graph.Permissions.CanReorder(device);

        // Act
        var allocated = AllocationTestHelpers.MeasureAllocatedBytes(() =>
        {
            for (var i = 0; i < 100; i++)
            {
                canWrite &= graph.Permissions.CanReorder(device);
            }
        });

        // Assert
        Assert.True(canWrite);
        Assert.Null(device.TryGetRegisteredSubject()!.TryGetProperty(KnownAttributes.Metadata));
        Assert.Equal(0, allocated);
    }

    private static void AssertSameDecisionsBeforeAndAfterTheFirstWrite(
        PermissionsTestGraph graph, IInterceptorSubject subject, bool canWriteSubject, bool canWriteProperty, string propertyName = PropertyName)
    {
        var registered = subject.TryGetRegisteredSubject()!;
        var propertiesBefore = registered.Properties;

        var decisionsBefore = Decide(graph, subject, propertyName);
        var propertiesAfter = registered.Properties;
        MetadataValues.Set(registered, null, ImmutableDictionary<string, JsonElement>.Empty);
        MetadataValues.Set(registered, propertyName, ImmutableDictionary<string, JsonElement>.Empty);
        var decisionsAfter = Decide(graph, subject, propertyName);

        Assert.Equal((canWriteSubject, canWriteProperty), decisionsBefore);
        Assert.Equal(propertiesBefore.AsEnumerable(), propertiesAfter.AsEnumerable());
        Assert.Equal(decisionsBefore, decisionsAfter);
        Assert.Equal(
            (graph.Permissions.CanWrite(GetMetadataMember(registered, null)), graph.Permissions.CanWrite(GetMetadataMember(registered, propertyName))),
            decisionsAfter);
    }

    private static (bool Subject, bool Property) Decide(PermissionsTestGraph graph, IInterceptorSubject subject, string propertyName) =>
        (graph.Permissions.CanWriteMetadata(subject, null), graph.Permissions.CanWriteMetadata(subject, propertyName));

    private static RegisteredSubjectProperty GetMetadataMember(RegisteredSubject subject, string? propertyName) =>
        subject.TryGetProperty(MetadataValues.GetMemberName(propertyName))!;

    private static LlmAgent AddAgent(PermissionsTestGraph graph)
    {
        // The agent keeps the services it is given until a turn runs, so an agent that never starts needs none of them.
        var agent = new LlmAgent(new AgentServices(null!, new AgentTurnTokenRegistry(), null!, TimeProvider.System, null!), NullLogger<LlmAgent>.Instance);
        graph.Root.Children = new Dictionary<string, IInterceptorSubject>(graph.Root.Children) { ["Agent"] = agent };
        return agent;
    }
}
