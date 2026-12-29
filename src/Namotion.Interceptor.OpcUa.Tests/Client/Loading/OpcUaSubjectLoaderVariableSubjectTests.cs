using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.OpcUa.Attributes;
using Namotion.Interceptor.OpcUa.Client;
using Namotion.Interceptor.OpcUa.Mapping;
using Opc.Ua;
using Opc.Ua.Client;

namespace Namotion.Interceptor.OpcUa.Tests.Client.Loading;

/// <summary>
/// References to subjects that the server represents by a Variable node.
/// </summary>
public class OpcUaSubjectLoaderVariableSubjectTests : OpcUaSubjectLoaderTestsBase
{
    private static readonly NodeId RootId = new(1, 0);

    [Fact]
    public async Task WhenAReferenceMapsToAVariableNode_ThenItsValueAndItsChildrenAreClaimed()
    {
        // Arrange
        var temperatureId = new NodeId(2001, 2);
        var unitId = new NodeId(2002, 2);
        var root = new VariableSubjectRoot(CreateSubjectContext());

        // Act
        var (source, monitoredItems) = await LoadAsync(root, new Dictionary<NodeId, ReferenceDescription[]>
        {
            [RootId] = [CreateTestReferenceDescription("Temperature", temperatureId)],
            [temperatureId] =
            [
                CreateTestReferenceDescription("Unit", unitId),
                CreateTestReferenceDescription("Unmapped", new NodeId(2003, 2))
            ]
        });

        // Assert
        AssertMonitoredAndClaimed(source, monitoredItems, temperatureId, unitId);
        Assert.True(source.TryGetNodeId(new PropertyReference(root.Temperature, "Value"), out var valueNodeId));
        Assert.Equal(temperatureId, valueNodeId);
        Assert.True(source.TryGetNodeId(new PropertyReference(root.Temperature, "Unit"), out var unitNodeId));
        Assert.Equal(unitId, unitNodeId);
    }

    [Theory]
    [InlineData(2002, 2003)]
    [InlineData(2003, 2002)]
    public async Task WhenTwoChildrenOfAVariableNodeShareAName_ThenTheSmallerNodeIdIsClaimed(uint firstId, uint secondId)
    {
        // Arrange
        var temperatureId = new NodeId(2001, 2);
        var root = new VariableSubjectRoot(CreateSubjectContext());

        // Act
        var (source, monitoredItems) = await LoadAsync(root, new Dictionary<NodeId, ReferenceDescription[]>
        {
            [RootId] = [CreateTestReferenceDescription("Temperature", temperatureId)],
            [temperatureId] =
            [
                CreateTestReferenceDescription("Unit", new NodeId(firstId, 2)),
                CreateTestReferenceDescription("Unit", new NodeId(secondId, 2))
            ]
        });

        // Assert
        AssertMonitoredAndClaimed(source, monitoredItems, temperatureId, new NodeId(2002, 2));
    }

    [Theory]
    [InlineData(2001, 2002)]
    [InlineData(2002, 2001)]
    public async Task WhenTwoVariableNodesMapToOneSubject_ThenTheSmallerNodeIdIsClaimed(uint firstId, uint secondId)
    {
        // Arrange
        var root = new VariableSubjectRoot(CreateSubjectContext());
        root.Alias = root.Temperature;

        // Act
        var (source, monitoredItems) = await LoadAsync(root, new Dictionary<NodeId, ReferenceDescription[]>
        {
            [RootId] =
            [
                CreateTestReferenceDescription("Temperature", new NodeId(firstId, 2)),
                CreateTestReferenceDescription("Alias", new NodeId(secondId, 2))
            ]
        });

        // Assert
        AssertMonitoredAndClaimed(source, monitoredItems, new NodeId(2001, 2));
    }

    private async Task<(OpcUaSubjectClientSource Source, IReadOnlyList<MonitoredItem> MonitoredItems)> LoadAsync(
        VariableSubjectRoot root, Dictionary<NodeId, ReferenceDescription[]> browseTree)
    {
        var mockSession = CreateMockSession();
        SetupBrowseAsync(mockSession, browseTree);
        var (loader, _, source) = CreateLoaderFor(root);
        var monitoredItems = await loader.LoadSubjectAsync(
            root, CreateObjectReferenceDescription("Root", RootId), mockSession.Object, CancellationToken.None);
        return (source, monitoredItems);
    }
}

[InterceptorSubject]
public partial class VariableSubjectRoot
{
    public VariableSubjectRoot()
    {
        Temperature = new VariableSubject();
    }

    [OpcUaNode("Temperature")]
    public partial VariableSubject Temperature { get; set; }

    [OpcUaNode("Alias")]
    public partial VariableSubject? Alias { get; set; }
}

[InterceptorSubject]
[OpcUaNode("VariableSubject", NodeClass = OpcUaNodeClass.Variable)]
public partial class VariableSubject
{
    [OpcUaNode("Value")]
    [OpcUaValue]
    public partial double Value { get; set; }

    [OpcUaNode("Unit")]
    public partial string? Unit { get; set; }
}
