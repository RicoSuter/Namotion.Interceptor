using System.Text.Json.Nodes;
using Namotion.Devices.Matter.Clusters;
using Namotion.Matter;
using Namotion.Matter.Clusters;

namespace Namotion.Devices.Matter.Tests;

public class MatterEventTests
{
    [Fact]
    public async Task WhenNodeReportsAnEvent_ThenClusterPublishesItsTypedRecord()
    {
        // Arrange
        var node = new MatterNodeBuilder(2)
            .Endpoint(1, 0, [DeviceTypes.GenericSwitch], Switch.Id)
            .Build();
        await using var session = await MatterTestSession.StartAsync(node);
        var cluster = (SwitchCluster)session.Controller.Nodes[2].Devices[1].Clusters[Switch.Id];
        var received = new List<SwitchMultiPressCompleteEvent>();
        using var subscription = ((IObservable<SwitchMultiPressCompleteEvent>)cluster).Subscribe(received.Add);

        // Act
        await session.SendAndWaitAsync("node_event", new JsonObject
        {
            ["node_id"] = 2, ["endpoint_id"] = 1, ["cluster_id"] = 59, ["event_id"] = Switch.Events.MultiPressComplete, ["event_number"] = 7,
            ["priority"] = 1, ["timestamp"] = 1764460800000, ["timestamp_type"] = 1,
            ["data"] = new JsonObject { ["previousPosition"] = 1, ["totalNumberOfPressesCounted"] = 3 }
        });

        // Assert
        var matterEvent = Assert.Single(received);
        Assert.Equal((byte)3, matterEvent.Data.TotalNumberOfPressesCounted);
        Assert.Equal(7UL, matterEvent.EventNumber);
        Assert.Equal("0000000000000002/1", matterEvent.DeviceId);
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1764460800000), matterEvent.Timestamp);
    }

    [Theory]
    [InlineData(MatterEventTimestampType.Epoch, true)]
    [InlineData(MatterEventTimestampType.DeviceUptime, false)]
    [InlineData(MatterEventTimestampType.ServerTime, false)]
    public void WhenEventHasATimestampType_ThenOnlyEpochTimeIsUsed(MatterEventTimestampType timestampType, bool usesDeviceTime)
    {
        // Arrange
        var nodeEvent = new MatterNodeEventReceivedEvent(1, new EventPath(1, 59, 1), 1, 1, 1764460800000, timestampType, default);
        var receivedAt = new DateTimeOffset(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);

        // Act
        var timestamp = MatterEventApplier.GetTimestamp(nodeEvent, receivedAt);

        // Assert
        Assert.Equal(usesDeviceTime ? DateTimeOffset.FromUnixTimeMilliseconds(1764460800000) : receivedAt, timestamp);
    }
}
