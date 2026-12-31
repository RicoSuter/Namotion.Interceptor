using Namotion.Matter.Clusters;
using Namotion.Matter.Testing;

namespace Namotion.Devices.Matter.Tests.Runtime;

public class MatterEndpointTreeTests
{
    [Fact]
    public async Task WhenBridgedDevicesHaveChildEndpoints_ThenTheyArePartsOfTheirDevice()
    {
        // Act
        await using var session = await MatterTestSession.StartAsync(MatterTestSession.ReadFixtureNode("bridge_node.json"));

        // Assert
        var node = session.Controller.Nodes[1];
        Assert.Equal(new ushort[] { 1, 3, 4, 7, 13 }, node.Devices.Keys.Order());
        Assert.Equal(new ushort[] { 5, 6 }, node.Devices[4].Parts.Keys.Order());
        Assert.Equal(new ushort[] { 8, 9, 10, 11 }, node.Devices[7].Parts.Keys.Order());
        Assert.Empty(node.Devices[13].Parts);
        Assert.Contains(Descriptor.Id, node.Devices[1].Clusters.Keys);
        Assert.Contains(OnOff.Id, node.Devices[1].Clusters.Keys);
    }

    [Fact]
    public async Task WhenAggregatorsAreNested_ThenTheirBridgedDevicesAreTopLevel()
    {
        // Act
        await using var session = await MatterTestSession.StartAsync(MatterTestSession.ReadFixtureNode("nested_aggregator_node.json"));

        // Assert
        var node = session.Controller.Nodes.Values.Single();
        Assert.Equal(new ushort[] { 3, 4, 5 }, node.Devices.Keys.Order());
        Assert.All(node.Devices.Values, device => Assert.Empty(device.Parts));
    }

    [Fact]
    public async Task WhenBridgedNodeIsAlsoAnAggregator_ThenItIsADeviceWithItsChildrenAsParts()
    {
        // Act
        await using var session = await MatterTestSession.StartAsync(MatterTestSession.ReadFixtureNode("zigbee_dali_bridge_node.json"));

        // Assert
        var node = session.Controller.Nodes.Values.Single();
        Assert.Equal(new ushort[] { 2, 3, 4 }, node.Devices.Keys.Order());
        Assert.Equal(new ushort[] { 5, 6, 7 }, node.Devices[2].Parts.Keys.Order());
        Assert.Equal(new ushort[] { 8, 9 }, node.Devices[3].Parts.Keys.Order());
        Assert.Equal(new ushort[] { 10, 11 }, node.Devices[4].Parts.Keys.Order());
    }

    [Fact]
    public async Task WhenEndpointHasNoKnownParent_ThenItIsATopLevelDevice()
    {
        // Arrange: the server does not know the parent of endpoint 3 yet, so it sends no entry for it
        var node = new MatterNodeBuilder(5)
            .Endpoint(1, 0, [DeviceTypes.OnOffPlugInUnit], OnOff.Id)
            .Endpoint(2, 1, [DeviceTypes.OnOffPlugInUnit], OnOff.Id)
            .Endpoint(3, 1, [DeviceTypes.OnOffPlugInUnit], OnOff.Id)
            .Build();
        node["endpoint_parents"]!.AsObject().Remove("3");

        // Act
        await using var session = await MatterTestSession.StartAsync(node);

        // Assert
        var subject = session.Controller.Nodes[5];
        Assert.Equal(new ushort[] { 1, 3 }, subject.Devices.Keys.Order());
        Assert.Equal(new ushort[] { 2 }, subject.Devices[1].Parts.Keys);
    }

    [Fact]
    public async Task WhenOutletsAreChildrenOfEndpointZero_ThenEachIsATopLevelPlug()
    {
        // Arrange
        var node = new MatterNodeBuilder(5)
            .Endpoint(1, 0, [DeviceTypes.OnOffPlugInUnit], OnOff.Id)
            .Endpoint(2, 0, [DeviceTypes.OnOffPlugInUnit], OnOff.Id)
            .Build();

        // Act
        await using var session = await MatterTestSession.StartAsync(node);

        // Assert
        Assert.Equal(new ushort[] { 1, 2 }, session.Controller.Nodes[5].Devices.Keys.Order());
    }

    [Fact]
    public async Task WhenOutletsHaveAComposedParent_ThenTheyArePartsOfIt()
    {
        // Arrange
        var node = new MatterNodeBuilder(5, "Power Strip")
            .Endpoint(1, 0, [DeviceTypes.PowerSource], PowerSource.Id)
            .Endpoint(2, 1, [DeviceTypes.OnOffPlugInUnit], OnOff.Id)
            .Endpoint(3, 1, [DeviceTypes.OnOffPlugInUnit], OnOff.Id)
            .Build();

        // Act
        await using var session = await MatterTestSession.StartAsync(node);

        // Assert
        var device = Assert.Single(session.Controller.Nodes[5].Devices.Values);
        Assert.Equal(new ushort[] { 2, 3 }, device.Parts.Keys.Order());
        Assert.Equal("Power Strip", device.Title);
        Assert.Equal(new string?[] { "Power Strip 2", "Power Strip 3" }, device.Parts.Values.Select(part => part.Title));
    }
}
