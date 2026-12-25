using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Namotion.Devices.Matter.Clusters;
using Namotion.Devices.Matter.Devices.Lights;
using Namotion.Devices.Matter.Runtime;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;
using Namotion.Matter.Clusters;
using Namotion.Matter.Server;
using Namotion.Matter.Testing;

namespace Namotion.Devices.Matter.Tests.Runtime;

public class MatterAvailabilityTests
{
    private static MatterNodeBuilder CreateBridge() => new MatterNodeBuilder(9, "Bridge")
        .Endpoint(1, 0, [DeviceTypes.Aggregator])
        .Endpoint(2, 1, [DeviceTypes.OnOffLight, DeviceTypes.BridgedNode], OnOff.Id, BridgedDeviceBasicInformation.Id)
        .Attribute(2, OnOff.Id, OnOff.Attributes.OnOff, true)
        .Attribute(2, BridgedDeviceBasicInformation.Id, BridgedDeviceBasicInformation.Attributes.NodeLabel, "Kitchen")
        .Attribute(2, BridgedDeviceBasicInformation.Id, BridgedDeviceBasicInformation.Attributes.Reachable, true)
        .Endpoint(3, 1, [DeviceTypes.OnOffLight, DeviceTypes.BridgedNode], OnOff.Id, BridgedDeviceBasicInformation.Id)
        .Attribute(3, OnOff.Id, OnOff.Attributes.OnOff, true)
        .Attribute(3, BridgedDeviceBasicInformation.Id, BridgedDeviceBasicInformation.Attributes.Reachable, true);

    private static bool? IsOn(MatterDevice device) => ((OnOffCluster)device.Clusters[OnOff.Id]).OnOff;

    [Fact]
    public async Task WhenNodeBecomesUnavailable_ThenReadingsAreNullAndIdentityStays()
    {
        // Arrange
        var bridge = CreateBridge();
        await using var session = await MatterTestSession.StartAsync(bridge.Build());
        var node = session.Controller.Nodes[9];
        var light = node.Devices[2];

        // Act
        await session.SendAndWaitAsync("node_updated", bridge.Unavailable().Build());

        // Assert
        Assert.Same(light, node.Devices[2]);
        Assert.Null(IsOn(light));
        Assert.False(light.IsConnected);
        Assert.False(node.IsConnected);
        Assert.Equal("Kitchen", light.Title);
        Assert.Equal("Bridge", node.Title);
    }

    [Fact]
    public async Task WhenNodeBecomesAvailableAgain_ThenReadingsReturn()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(CreateBridge().Unavailable().Build());
        var light = session.Controller.Nodes[9].Devices[2];
        var isOnWhileUnavailable = IsOn(light);

        // Act
        await session.SendAndWaitAsync("node_updated", CreateBridge().Build());

        // Assert
        Assert.Null(isOnWhileUnavailable);
        Assert.True(IsOn(light));
        Assert.True(light.IsConnected);
    }

    [Fact]
    public async Task WhenBridgedDeviceIsUnreachable_ThenOnlyItsReadingsAreNull()
    {
        // Arrange
        var bridge = CreateBridge().Attribute(2, BridgedDeviceBasicInformation.Id, BridgedDeviceBasicInformation.Attributes.Reachable, false);

        // Act
        await using var session = await MatterTestSession.StartAsync(bridge.Build());

        // Assert
        var node = session.Controller.Nodes[9];
        Assert.Null(IsOn(node.Devices[2]));
        Assert.False(node.Devices[2].IsConnected);
        Assert.True(IsOn(node.Devices[3]));
        Assert.True(node.Devices[3].IsConnected);
    }

    [Fact]
    public async Task WhenBridgedDeviceBecomesReachableAgain_ThenNodeIsRefreshedAndReadingsReturn()
    {
        // Arrange
        var bridge = CreateBridge();
        await using var session = await MatterTestSession.StartAsync(bridge.Build());
        var light = session.Controller.Nodes[9].Devices[2];
        session.Server.Handler = request => request["command"]!.GetValue<string>() == "get_node" ? bridge.Build() : null;

        // Act
        await session.SendAndWaitAsync("attribute_updated", new JsonArray(9, "2/57/17", false));
        var isOnWhileUnreachable = IsOn(light);
        await session.SendAndWaitAsync("attribute_updated", new JsonArray(9, "2/6/0", false));
        var isOnAfterIgnoredUpdate = IsOn(light);
        await session.Server.SendEventAsync("attribute_updated", new JsonArray(9, "2/57/17", true));
        await session.Server.ReadRequestAsync("get_node");
        await AsyncTestHelpers.WaitUntilAsync(() => light.IsConnected);

        // Assert
        Assert.Null(isOnWhileUnreachable);
        Assert.Null(isOnAfterIgnoredUpdate);
        Assert.True(IsOn(light));
    }

    [Fact]
    public async Task WhenConnectionClosesWhileARefreshWaits_ThenTheFailureIsLoggedInPlainWords()
    {
        // Arrange
        var logger = new RecordingLogger<MatterController>();
        await using var session = await MatterTestSession.StartAsync(logger, CreateBridge().Build());
        session.Server.LeaveUnansweredRequestsOpen = true;
        await session.SendAndWaitAsync("attribute_updated", new JsonArray(9, "2/57/17", false));
        await session.Server.SendEventAsync("attribute_updated", new JsonArray(9, "2/57/17", true));
        await session.Server.ReadRequestAsync("get_node");

        // Act
        await session.MoveToUnreachableServerAsync();

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => logger.Entries.Any(IsRefreshFailure));
        var entry = Assert.Single(logger.Entries, IsRefreshFailure);
        Assert.Equal("The connection to the Matter server was closed.", entry.Exception?.Message);
    }

    [Fact]
    public async Task WhenRefreshFails_ThenItIsRetriedUntilTheDeviceIsAvailable()
    {
        // Arrange
        var bridge = CreateBridge();
        var timeProvider = new FakeTimeProvider();
        await using var session = await MatterTestSession.StartAsync(new RecordingLogger<MatterController>(), timeProvider, bridge.Build());
        var light = session.Controller.Nodes[9].Devices[2];
        var refreshes = 0;
        session.Server.Handler = request => request["command"]!.GetValue<string>() == "get_node" ? Refresh() : null;
        await session.SendAndWaitAsync("attribute_updated", new JsonArray(9, "2/57/17", false));

        // Act
        await session.Server.SendEventAsync("attribute_updated", new JsonArray(9, "2/57/17", true));

        // Assert: the retry waits on the fake clock, which is advanced until it ran
        await AsyncTestHelpers.WaitUntilAsync(() =>
        {
            timeProvider.Advance(TimeSpan.FromSeconds(1));
            return light.IsConnected;
        });
        Assert.True(IsOn(light));
        Assert.Equal(2, Volatile.Read(ref refreshes));

        JsonNode Refresh() => Interlocked.Increment(ref refreshes) == 1
            ? throw new FakeMatterServerErrorException(new JsonObject { ["error_code"] = 0, ["details"] = "busy" })
            : bridge.Build();
    }

    [Fact]
    public async Task WhenDevicesBecomeReachableWhileARefreshRuns_ThenOneMoreRefreshFollowsIt()
    {
        // Arrange
        var bridge = CreateBridge();
        await using var session = await MatterTestSession.StartAsync(bridge.Build());
        var node = session.Controller.Nodes[9];
        session.Server.LeaveUnansweredRequestsOpen = true;
        await session.Server.SendEventAsync("attribute_updated", new JsonArray(9, "2/57/17", false));
        await session.SendAndWaitAsync("attribute_updated", new JsonArray(9, "3/57/17", false));

        // Act
        await session.Server.SendEventAsync("attribute_updated", new JsonArray(9, "2/57/17", true));
        var first = await session.Server.ReadRequestAsync("get_node");
        await session.SendAndWaitAsync("attribute_updated", new JsonArray(9, "3/57/17", true));
        await session.SendAndWaitAsync("attribute_updated", new JsonArray(9, "3/6/0", false));
        await session.Server.AnswerAsync(first, bridge.Build());
        var second = await session.Server.ReadRequestAsync("get_node");
        await session.Server.AnswerAsync(second, bridge.Build());

        // Assert: the refreshed node waits in the event channel after the refresh ended, so its outcome is awaited; two
        // requests while a refresh ran add one refresh, and a third, which would stay unanswered, would keep it running
        await AsyncTestHelpers.WaitUntilAsync(() => node.Devices[2].IsConnected && node.Devices[3].IsConnected);
        var refresher = session.Controller.Applier.Refresher!;
        await AsyncTestHelpers.WaitUntilAsync(() => !refresher.IsRunning(9));
        Assert.Equal(0, CountRequests(session.Server, "get_node"));
    }

    [Fact]
    public async Task WhenNodeIsRemovedWhileARefreshWaitsToRetry_ThenTheRetriesStop()
    {
        // Arrange
        var timeProvider = new FakeTimeProvider();
        await using var session = await MatterTestSession.StartAsync(new RecordingLogger<MatterController>(), timeProvider, CreateBridge().Build());
        session.Server.Handler = request => request["command"]!.GetValue<string>() == "get_node"
            ? throw new FakeMatterServerErrorException(new JsonObject { ["error_code"] = 0, ["details"] = "busy" })
            : null;
        await session.SendAndWaitAsync("attribute_updated", new JsonArray(9, "2/57/17", false));
        await session.Server.SendEventAsync("attribute_updated", new JsonArray(9, "2/57/17", true));
        await session.Server.ReadRequestAsync("get_node");
        var refresher = session.Controller.Applier.Refresher!;

        // Act
        await session.SendAndWaitAsync("node_removed", 9);

        // Assert: the retry wait runs on the fake clock, which is advanced until the refresh ended
        await AsyncTestHelpers.WaitUntilAsync(() =>
        {
            timeProvider.Advance(TimeSpan.FromMinutes(1));
            return !refresher.IsRunning(9);
        });
        Assert.Equal(0, CountRequests(session.Server, "get_node"));
    }

    [Fact]
    public async Task WhenConnectionIsLostWhileARefreshWaitsToRetry_ThenTheRetriesStop()
    {
        // Arrange
        var timeProvider = new FakeTimeProvider();
        var logger = new RecordingLogger<MatterController>();
        await using var session = await MatterTestSession.StartAsync(logger, timeProvider, CreateBridge().Build());
        session.Server.Handler = request => request["command"]!.GetValue<string>() == "get_node"
            ? throw new FakeMatterServerErrorException(new JsonObject { ["error_code"] = 0, ["details"] = "busy" })
            : null;
        await session.SendAndWaitAsync("attribute_updated", new JsonArray(9, "2/57/17", false));
        await session.Server.SendEventAsync("attribute_updated", new JsonArray(9, "2/57/17", true));
        await session.Server.ReadRequestAsync("get_node");

        // The failure is logged right before the refresh waits to retry.
        await AsyncTestHelpers.WaitUntilAsync(() => logger.Entries.Any(IsRefreshFailure));
        var refresher = session.Controller.Applier.Refresher!;

        // Act
        session.Server.CloseClient();
        await AsyncTestHelpers.WaitUntilAsync(() => refresher.IsStopped);
        timeProvider.Advance(TimeSpan.FromMinutes(5));

        // Assert: a retry while the connection is gone fails and logs a second failure before the node's run ends
        await AsyncTestHelpers.WaitUntilAsync(() => !refresher.IsRunning(9));
        Assert.Single(logger.Entries, IsRefreshFailure);
        Assert.Equal(0, CountRequests(session.Server, "get_node"));
    }

    /// <summary>Takes the requests the server received so far and counts those with the command.</summary>
    private static int CountRequests(FakeMatterServer server, string command)
    {
        var count = 0;
        while (server.Requests.Reader.TryRead(out var request))
        {
            count += request["command"]!.GetValue<string>() == command ? 1 : 0;
        }

        return count;
    }

    [Fact]
    public async Task WhenDeviceIsUnavailable_ThenItsOperationsSayItIsNotConnected()
    {
        // Arrange
        var bridge = CreateBridge().Attribute(2, BridgedDeviceBasicInformation.Id, BridgedDeviceBasicInformation.Attributes.Reachable, false);
        await using var session = await MatterTestSession.StartAsync(bridge.Build());
        var light = (MatterOnOffLight)session.Controller.Nodes[9].Devices[2];

        // Act
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => light.TurnOnAsync(CancellationToken.None));

        // Assert
        Assert.Equal("The device is not connected.", exception.Message);
    }

    private static bool IsRefreshFailure((LogLevel Level, string Message, Exception? Exception) entry)
        => entry.Message.StartsWith("Refreshing", StringComparison.Ordinal);

    [Fact]
    public async Task WhenConnectionIsLost_ThenNodesReportDisconnectedAndReadingsAreNull()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(CreateBridge().Build());
        var node = session.Controller.Nodes[9];
        var light = node.Devices[2];

        // Act
        session.Server.CloseClient();

        // The controller reports disconnected as the last step of clearing its state.
        await AsyncTestHelpers.WaitUntilAsync(() => !session.Controller.IsConnected);

        // Assert
        Assert.Null(IsOn(light));
        Assert.False(light.IsConnected);
        Assert.False(node.IsConnected);
        Assert.Null(session.Controller.ServerVersion);
        await Assert.ThrowsAsync<InvalidOperationException>(() => ((OnOffCluster)light.Clusters[OnOff.Id]).OnAsync());
    }

    [Fact]
    public async Task WhenServerClosesTheConnection_ThenOneWarningWithoutStackTraceIsLogged()
    {
        // Arrange
        var logger = new RecordingLogger<MatterController>();
        await using var session = await MatterTestSession.StartAsync(logger, CreateBridge().Build());

        // Act
        session.Server.CloseClient();
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller.Status == HomeBlaze.Abstractions.ServiceStatus.Error);

        // Assert
        var warning = Assert.Single(logger.Entries, entry => entry.Level >= LogLevel.Warning);
        Assert.Null(warning.Exception);
        Assert.Contains("was lost: The Matter server closed the connection.", warning.Message, StringComparison.Ordinal);
    }

    [UnixFact]
    public async Task WhenSocketFileDoesNotExist_ThenStatusNamesTheSocketAndTheComposeProfile()
    {
        // Arrange
        var socketPath = Path.Combine(Path.GetTempPath(), $"matter-{Guid.NewGuid():N}.sock");
        var logger = new RecordingLogger<MatterController>();
        using var controller = new MatterController(logger) { ServerUrl = UnixSocketUrl.FromPath(socketPath).AbsoluteUri };
        ((IInterceptorSubject)controller).Context.AddFallbackContext(InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry());

        // Act
        await controller.StartAsync(CancellationToken.None);
        string? statusMessage;
        try
        {
            await AsyncTestHelpers.WaitUntilAsync(() => controller.Status == HomeBlaze.Abstractions.ServiceStatus.Error);
            statusMessage = controller.StatusMessage;
        }
        finally
        {
            await controller.StopAsync(CancellationToken.None);
        }

        // Assert
        var warning = Assert.Single(logger.Entries, entry => entry.Level >= LogLevel.Warning).Message;
        var expected = $"The socket {socketPath} does not exist. Start the Matter server (compose profile \"matter\").";
        Assert.Equal(expected, statusMessage);
        Assert.Equal($"The connection to the Matter server failed: {expected}", warning);
    }

    [UnixFact]
    public async Task WhenSocketUrlHasAHost_ThenStatusSaysTheUrlIsNotValidInsteadOfConnecting()
    {
        // Arrange
        var logger = new RecordingLogger<MatterController>();
        using var controller = new MatterController(logger) { ServerUrl = "unix://data/Matter/Server/matter.sock" };
        ((IInterceptorSubject)controller).Context.AddFallbackContext(InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry());

        // Act
        await controller.StartAsync(CancellationToken.None);
        string? statusMessage;
        try
        {
            await AsyncTestHelpers.WaitUntilAsync(() => controller.Status == HomeBlaze.Abstractions.ServiceStatus.Error);
            statusMessage = controller.StatusMessage;
        }
        finally
        {
            await controller.StopAsync(CancellationToken.None);
        }

        // Assert
        const string expected = "'unix://data/Matter/Server/matter.sock' is not a valid server URL. Enter the socket as an absolute path: unix:///path/to/socket.";
        Assert.Equal(expected, statusMessage);
        Assert.Equal(expected, Assert.Single(logger.Entries, entry => entry.Level >= LogLevel.Warning).Message);
    }

    [Fact]
    public async Task WhenServerUrlChanges_ThenControllerReconnectsAndKeepsItsSubjects()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(CreateBridge().Build());
        var light = session.Controller.Nodes[9].Devices[2];
        await using var otherServer = await FakeMatterServer.StartAsync();
        var otherBridge = CreateBridge().Attribute(2, OnOff.Id, OnOff.Attributes.OnOff, false).Build();
        otherServer.Handler = request => request["command"]!.GetValue<string>() == "start_listening" ? new JsonArray(otherBridge) : null;

        // Act
        session.Controller.ServerUrl = otherServer.Url.ToString();
        await session.Controller.ApplyConfigurationAsync(CancellationToken.None);
        await otherServer.ReadRequestAsync("start_listening");
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller.IsConnected && IsOn(light) == false);

        // Assert
        Assert.Same(light, session.Controller.Nodes[9].Devices[2]);
    }
}
