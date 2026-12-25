using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.Matter.Clusters;
using Namotion.Devices.Matter.Runtime;
using Namotion.Interceptor.Testing;
using Namotion.Matter;
using Namotion.Matter.Clusters;
using Namotion.Matter.Events;
using Namotion.Matter.Testing;

namespace Namotion.Devices.Matter.Tests.Runtime;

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

    [Fact]
    public void WhenEpochTimestampIsOutOfRange_ThenFormatExceptionIsThrown()
    {
        // Arrange
        var nodeEvent = new MatterNodeEventReceivedEvent(1, new EventPath(1, 59, 1), 1, 1, long.MaxValue, MatterEventTimestampType.Epoch, default);

        // Act & Assert
        Assert.Throws<FormatException>(() => MatterEventApplier.GetTimestamp(nodeEvent, DateTimeOffset.UtcNow));
    }

    [Fact]
    public async Task WhenEventTimestampIsOutOfRange_ThenTheEventIsSkippedAndLaterEventsAreApplied()
    {
        // Arrange
        var node = new MatterNodeBuilder(2).Endpoint(1, 0, [DeviceTypes.GenericSwitch], Switch.Id).Build();
        await using var session = await MatterTestSession.StartAsync(node);
        var cluster = (SwitchCluster)session.Controller.Nodes[2].Devices[1].Clusters[Switch.Id];
        var received = new List<SwitchInitialPressEvent>();
        using var subscription = ((IObservable<SwitchInitialPressEvent>)cluster).Subscribe(received.Add);

        // Act
        await session.Server.SendEventAsync("node_event", CreateInitialPress(eventNumber: 1, timestamp: long.MaxValue));
        await session.SendAndWaitAsync("node_event", CreateInitialPress(eventNumber: 2, timestamp: 1764460800000));

        // Assert
        Assert.Equal(2UL, Assert.Single(received).EventNumber);
    }

    [Fact]
    public async Task WhenAnEventArrivesAgain_ThenItIsPublishedOnce()
    {
        // Arrange
        var node = new MatterNodeBuilder(2).Endpoint(1, 0, [DeviceTypes.GenericSwitch], Switch.Id).Build();
        await using var session = await MatterTestSession.StartAsync(node);
        var cluster = (SwitchCluster)session.Controller.Nodes[2].Devices[1].Clusters[Switch.Id];
        var received = new List<SwitchInitialPressEvent>();
        using var subscription = ((IObservable<SwitchInitialPressEvent>)cluster).Subscribe(received.Add);

        // Act
        await session.Server.SendEventAsync("node_event", CreateInitialPress(eventNumber: 5, timestamp: 1764460800000));
        await session.Server.SendEventAsync("node_event", CreateInitialPress(eventNumber: 4, timestamp: 1764460800000));
        await session.Server.SendEventAsync("node_event", CreateInitialPress(eventNumber: 5, timestamp: 1764460800000));
        await session.SendAndWaitAsync("node_event", CreateInitialPress(eventNumber: 6, timestamp: 1764460800000));

        // Assert
        Assert.Equal([5UL, 6UL], received.Select(matterEvent => matterEvent.EventNumber));
    }

    [Fact]
    public async Task WhenControllerConnectsToARestartedServer_ThenEventsItDeliveredBeforeAreDroppedAndNewOnesPublished()
    {
        // Arrange
        var node = new MatterNodeBuilder(2).Endpoint(1, 0, [DeviceTypes.GenericSwitch], Switch.Id).Build();
        await using var session = await MatterTestSession.StartAsync(node);
        await session.SendAndWaitAsync("node_event", CreateInitialPress(eventNumber: 5, timestamp: 1764460800000));
        var cluster = (SwitchCluster)session.Controller.Nodes[2].Devices[1].Clusters[Switch.Id];
        var received = new List<SwitchInitialPressEvent>();
        using var subscription = ((IObservable<SwitchInitialPressEvent>)cluster).Subscribe(received.Add);

        // The restarted server is reached at another address, as the fake server serves one connection.
        await using var restarted = await FakeMatterServer.StartAsync();
        restarted.Handler = request => request["command"]!.GetValue<string>() == "start_listening" ? new JsonArray(node.DeepClone()) : null;
        session.Controller.ServerUrl = restarted.Url.ToString();
        await session.Controller.ApplyConfigurationAsync(CancellationToken.None);
        await restarted.ReadRequestAsync("start_listening");
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller.Status == HomeBlaze.Abstractions.ServiceStatus.Running);

        // Act
        await restarted.SendEventAsync("node_event", CreateInitialPress(eventNumber: 5, timestamp: 1764460800000));
        await restarted.SendEventAsync("node_event", CreateInitialPress(eventNumber: 6, timestamp: 1764460800000));

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => received.Count > 0);
        Assert.Equal(6UL, Assert.Single(received).EventNumber);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhenTheDeviceBehindANodeIdChanges_ThenItsEventsAreNumberedAnew(bool hasUniqueId)
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(CreateSwitchNode(hasUniqueId, "A").Build());
        await session.SendAndWaitAsync("node_event", CreateInitialPress(eventNumber: 5, timestamp: 1764460800000));
        var cluster = (SwitchCluster)session.Controller.Nodes[2].Devices[1].Clusters[Switch.Id];
        var received = new List<SwitchInitialPressEvent>();
        using var subscription = ((IObservable<SwitchInitialPressEvent>)cluster).Subscribe(received.Add);

        // Act
        await session.SendAndWaitAsync("node_updated", CreateSwitchNode(hasUniqueId, "A").Build());
        await session.SendAndWaitAsync("node_event", CreateInitialPress(eventNumber: 1, timestamp: 1764460800000));
        await session.SendAndWaitAsync("node_updated", CreateSwitchNode(hasUniqueId, "B").Build());
        await session.SendAndWaitAsync("node_event", CreateInitialPress(eventNumber: 2, timestamp: 1764460800000));

        // Assert
        Assert.Equal(2UL, Assert.Single(received).EventNumber);
    }

    private static MatterNodeBuilder CreateSwitchNode(bool hasUniqueId, string identity)
    {
        var builder = new MatterNodeBuilder(2).Endpoint(1, 0, [DeviceTypes.GenericSwitch], Switch.Id);
        return hasUniqueId
            ? builder.Attribute(0, BasicInformation.Id, BasicInformation.Attributes.UniqueId, identity)
            : builder
                .Attribute(0, BasicInformation.Id, BasicInformation.Attributes.VendorId, 0xFFF1)
                .Attribute(0, BasicInformation.Id, BasicInformation.Attributes.ProductId, 0x8000)
                .Attribute(0, BasicInformation.Id, BasicInformation.Attributes.SerialNumber, identity);
    }

    [Fact]
    public async Task WhenNodeIsCommissionedAgainUnderItsId_ThenItsEventsAreNumberedAnew()
    {
        // Arrange
        var node = new MatterNodeBuilder(2).Endpoint(1, 0, [DeviceTypes.GenericSwitch], Switch.Id).Build();
        await using var session = await MatterTestSession.StartAsync(node);
        await session.SendAndWaitAsync("node_event", CreateInitialPress(eventNumber: 5, timestamp: 1764460800000));
        var cluster = (SwitchCluster)session.Controller.Nodes[2].Devices[1].Clusters[Switch.Id];
        var received = new List<SwitchInitialPressEvent>();
        using var subscription = ((IObservable<SwitchInitialPressEvent>)cluster).Subscribe(received.Add);

        // Act
        await session.SendAndWaitAsync("node_added", node.DeepClone());
        await session.SendAndWaitAsync("node_event", CreateInitialPress(eventNumber: 1, timestamp: 1764460800000));

        // Assert
        Assert.Equal(1UL, Assert.Single(received).EventNumber);
    }

    [Fact]
    public async Task WhenClusterObserverThrows_ThenItIsLoggedAndEveryObserverStillGetsEveryEvent()
    {
        // Arrange
        var logger = new RecordingLogger<MatterController>();
        var node = new MatterNodeBuilder(2).Endpoint(1, 0, [DeviceTypes.GenericSwitch], Switch.Id).Build();
        await using var session = await MatterTestSession.StartAsync(logger, node);
        var cluster = (IObservable<SwitchInitialPressEvent>)session.Controller.Nodes[2].Devices[1].Clusters[Switch.Id];
        var throwingCalls = 0;
        using var throwing = cluster.Subscribe(_ =>
        {
            throwingCalls++;
            throw new InvalidOperationException("observer");
        });
        var received = new List<SwitchInitialPressEvent>();
        using var recording = cluster.Subscribe(received.Add);

        // Act
        await session.SendAndWaitAsync("node_event", CreateInitialPress(eventNumber: 1, timestamp: 1764460800000));
        await session.SendAndWaitAsync("node_event", CreateInitialPress(eventNumber: 2, timestamp: 1764460800000));

        // Assert
        Assert.True(session.Controller.IsConnected);
        Assert.Equal([1UL, 2UL], received.Select(matterEvent => matterEvent.EventNumber));
        Assert.Equal(2, throwingCalls);
        Assert.Equal(2, logger.Entries.Count(entry => entry.Level == LogLevel.Error && entry.Exception?.Message == "observer"));
    }

    [Fact]
    public async Task WhenNodeIsRemoved_ThenTheEventsOfItsClustersComplete()
    {
        // Arrange
        var node = new MatterNodeBuilder(2).Endpoint(1, 0, [DeviceTypes.GenericSwitch], Switch.Id).Build();
        await using var session = await MatterTestSession.StartAsync(node);
        var cluster = (IObservable<SwitchInitialPressEvent>)session.Controller.Nodes[2].Devices[1].Clusters[Switch.Id];
        var completed = new TaskCompletionSource();
        using var subscription = cluster.Subscribe(_ => { }, () => completed.TrySetResult());

        // Act
        await session.SendAndWaitAsync("node_removed", 2);

        // Assert
        await completed.Task.WaitAsync(TestTimeouts.Default);
        var lateCompleted = false;
        using var lateSubscription = cluster.Subscribe(_ => { }, () => lateCompleted = true);
        Assert.True(lateCompleted);
    }

    [Fact]
    public void WhenSubscriptionIsDisposed_ThenTheObserverGetsNoMoreEvents()
    {
        // Arrange
        var subject = new MatterEventSubject<int>();
        var received = new List<int>();
        var subscription = subject.Subscribe(received.Add);
        subject.Publish(1, NullLogger.Instance);

        // Act
        subscription.Dispose();
        subject.Publish(2, NullLogger.Instance);

        // Assert
        Assert.Equal([1], received);
    }

    private static JsonObject CreateInitialPress(int eventNumber, long timestamp) => new()
    {
        ["node_id"] = 2, ["endpoint_id"] = 1, ["cluster_id"] = 59, ["event_id"] = Switch.Events.InitialPress, ["event_number"] = eventNumber,
        ["priority"] = 1, ["timestamp"] = timestamp, ["timestamp_type"] = 1, ["data"] = new JsonObject { ["newPosition"] = 1 }
    };
}
