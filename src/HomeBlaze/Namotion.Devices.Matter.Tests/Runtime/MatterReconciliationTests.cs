using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Namotion.Devices.Matter.Clusters;
using Namotion.Interceptor.Testing;
using Namotion.Matter.Clusters;
using Namotion.Matter.Testing;

namespace Namotion.Devices.Matter.Tests.Runtime;

public class MatterReconciliationTests
{
    [Fact]
    public async Task WhenSameNodeIsUpdated_ThenSubjectsAreKeptInPlace()
    {
        // Arrange
        var node = MatterNodeBuilder.CreateLight().Build();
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
        await using var session = await MatterTestSession.StartAsync(MatterNodeBuilder.CreateLight().Build());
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
        await using var session = await MatterTestSession.StartAsync(MatterNodeBuilder.CreateLight().Build());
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
        await session.SendAndWaitAsync("node_added", MatterNodeBuilder.CreateLight().Build());
        var added = session.Controller.Nodes.ContainsKey(7);
        await session.SendAndWaitAsync("node_removed", 7);

        // Assert
        Assert.True(added);
        Assert.Empty(session.Controller.Nodes);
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
        await using var session = await MatterTestSession.StartAsync(unreadable, MatterNodeBuilder.CreateLight().Build());

        // Assert
        Assert.Equal([7UL], session.Controller.Nodes.Keys);
    }

    [Fact]
    public async Task WhenEndpointParentsFormACycle_ThenTheNodeIsLoggedAndSkippedAndTheOtherNodesAreApplied()
    {
        // Arrange: endpoint 1's parent is 2 and endpoint 2's parent is 1
        var logger = new RecordingLogger<MatterController>();
        var cyclic = new MatterNodeBuilder(8)
            .Endpoint(1, 2, [DeviceTypes.OnOffLight], OnOff.Id)
            .Endpoint(2, 1, [DeviceTypes.OnOffLight], OnOff.Id)
            .Build();

        // Act
        await using var session = await MatterTestSession.StartAsync(logger, cyclic, MatterNodeBuilder.CreateLight().Build());

        // Assert
        Assert.Equal([7UL], session.Controller.Nodes.Keys);
        var warning = Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.IsType<FormatException>(warning.Exception);
    }

    [Fact]
    public async Task WhenEndpointIsItsOwnParentOrItsParentsEndInACycle_ThenTheNodeIsLeftOut()
    {
        // Arrange: node 8's endpoint 1 is its own parent; node 9's endpoint 3 leads into the cycle of endpoints 1 and 2
        var logger = new RecordingLogger<MatterController>();
        var selfParent = new MatterNodeBuilder(8).Endpoint(1, 1, [DeviceTypes.OnOffLight], OnOff.Id).Build();
        var chainIntoCycle = new MatterNodeBuilder(9)
            .Endpoint(1, 2, [DeviceTypes.OnOffLight], OnOff.Id)
            .Endpoint(2, 1, [DeviceTypes.OnOffLight], OnOff.Id)
            .Endpoint(3, 1, [DeviceTypes.OnOffLight], OnOff.Id)
            .Build();

        // Act
        await using var session = await MatterTestSession.StartAsync(logger, selfParent, chainIntoCycle, MatterNodeBuilder.CreateLight().Build());

        // Assert
        Assert.Equal([7UL], session.Controller.Nodes.Keys);
        Assert.Equal(2, logger.Entries.Count(entry => entry.Level == LogLevel.Warning && entry.Exception is FormatException));
    }

    [Fact]
    public async Task WhenAnUpdateOfANodeCannotBeRead_ThenTheNodeIsLeftOutUntilAnUpdateCanBeRead()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(MatterNodeBuilder.CreateLight().Build());
        var cyclic = new MatterNodeBuilder(7)
            .Endpoint(1, 2, [DeviceTypes.OnOffLight], OnOff.Id)
            .Endpoint(2, 1, [DeviceTypes.OnOffLight], OnOff.Id)
            .Build();

        // Act
        await session.SendAndWaitAsync("node_updated", cyclic);
        var isLeftOut = !session.Controller.Nodes.ContainsKey(7);
        await session.SendAndWaitAsync("node_updated", MatterNodeBuilder.CreateLight().Build());

        // Assert
        Assert.True(isLeftOut);
        Assert.True(session.Controller.Nodes[7].IsConnected);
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
        Assert.Equal(["Identify", "On/off", "Descriptor"], clusters.Values.Select(cluster => cluster.Title));
    }
}
