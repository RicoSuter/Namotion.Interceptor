using System.Text.Json.Nodes;
using Namotion.Devices.Matter.Clusters;
using Namotion.Interceptor.Testing;
using Namotion.Matter.Clusters;

namespace Namotion.Devices.Matter.Tests;

public class MatterReconciliationTests
{
    private static MatterNodeBuilder CreateLightNode() => new MatterNodeBuilder(7)
        .Endpoint(1, 0, [DeviceTypes.OnOffLight], OnOff.Id)
        .Attribute(1, OnOff.Id, OnOff.Attributes.OnOff, true);

    [Fact]
    public async Task WhenSameNodeIsUpdated_ThenSubjectsAreKeptInPlace()
    {
        // Arrange
        var node = CreateLightNode().Build();
        await using var session = await MatterTestSession.StartAsync(node);
        var subject = session.Controller.Nodes[7];
        var devices = subject.Devices;
        var cluster = subject.Devices[1].Clusters[OnOff.Id];

        // Act
        await session.SendAndWaitAsync("node_updated", node.DeepClone());

        // Assert
        Assert.Same(subject, session.Controller.Nodes[7]);
        Assert.Same(devices, subject.Devices);
        Assert.Same(cluster, subject.Devices[1].Clusters[OnOff.Id]);
    }

    [Fact]
    public async Task WhenAttributeIsUpdated_ThenRawClusterValueChanges()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(CreateLightNode().Build());
        var onOff = (OnOffCluster)session.Controller.Nodes[7].Devices[1].Clusters[OnOff.Id];

        // Act
        await session.SendAndWaitAsync("attribute_updated", new JsonArray(7, "1/6/0", false));

        // Assert
        Assert.False(onOff.OnOff);
    }

    [Fact]
    public async Task WhenDeviceTypesChange_ThenDeviceIsReplaced()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(CreateLightNode().Build());
        var light = session.Controller.Nodes[7].Devices[1];

        // Act
        await session.SendAndWaitAsync("node_updated", new MatterNodeBuilder(7).Endpoint(1, 0, [DeviceTypes.OnOffPlugInUnit], OnOff.Id).Build());

        // Assert
        Assert.NotSame(light, session.Controller.Nodes[7].Devices[1]);
        Assert.Equal([DeviceTypes.OnOffPlugInUnit], session.Controller.Nodes[7].Devices[1].DeviceTypes);
    }

    [Fact]
    public async Task WhenNodeIsAddedAndRemoved_ThenNodesFollow()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync();

        // Act
        await session.SendAndWaitAsync("node_added", CreateLightNode().Build());
        var added = session.Controller.Nodes.ContainsKey(7);
        await session.SendAndWaitAsync("node_removed", 7);

        // Assert
        Assert.True(added);
        Assert.Empty(session.Controller.Nodes);
    }

    [Fact]
    public async Task WhenEndpointIsAdded_ThenNodeIsRequestedAndApplied()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(CreateLightNode().Build());
        var withPlug = CreateLightNode().Endpoint(2, 0, [DeviceTypes.OnOffPlugInUnit], OnOff.Id).Build();
        session.Server.Handler = request => request["command"]!.GetValue<string>() == "get_node" ? withPlug.DeepClone() : null;

        // Act
        await session.Server.SendEventAsync("endpoint_added", new JsonObject { ["node_id"] = 7, ["endpoint_id"] = 2 });

        // Assert
        var request = await session.Server.ReadRequestAsync("get_node");
        Assert.Equal(7, request["args"]!["node_id"]!.GetValue<int>());
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller.Nodes[7].Devices.ContainsKey(2));
    }

    [Fact]
    public async Task WhenOneNodeCannotBeRead_ThenTheOtherNodesAreApplied()
    {
        // Arrange
        var unreadable = new MatterNodeBuilder(8)
            .Endpoint(1, 0, [DeviceTypes.OnOffLight], OnOff.Id)
            .Attribute(1, Descriptor.Id, Descriptor.Attributes.DeviceTypeList, "not a list")
            .Build();

        // Act
        await using var session = await MatterTestSession.StartAsync(unreadable, CreateLightNode().Build());

        // Assert
        Assert.Equal([7UL], session.Controller.Nodes.Keys);
    }

    [Fact]
    public async Task WhenEndpointListsItsClusters_ThenClustersAreOrderedByIdAndTitledWithTheirNames()
    {
        // Arrange
        var node = new MatterNodeBuilder(7).Endpoint(1, 0, [DeviceTypes.OnOffLight], OnOff.Id, Identify.Id).Build();

        // Act
        await using var session = await MatterTestSession.StartAsync(node);

        // Assert
        var clusters = session.Controller.Nodes[7].Devices[1].Clusters;
        Assert.Equal([Identify.Id, OnOff.Id, Descriptor.Id], clusters.Keys);
        Assert.Equal(["Identify", "OnOff", "Descriptor"], clusters.Values.Select(cluster => cluster.Title));
    }
}
