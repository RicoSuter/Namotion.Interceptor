using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Namotion.Devices.Matter.Devices.Lights;
using Namotion.Interceptor.Testing;
using Namotion.Matter.Clusters;
using Namotion.Matter.Testing;

namespace Namotion.Devices.Matter.Tests.Controller;

/// <summary>The connection loop of the controller, in situations it cannot handle as a lost connection.</summary>
public class MatterControllerLoopTests
{
    [Fact]
    public async Task WhenTheRetryIntervalIsLongerThanAWaitCanBe_ThenTheControllerStillWaitsAndConnectsAfterAnApply()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync();
        await using var other = await FakeMatterServer.StartAsync();
        other.Handler = request => request["command"]!.GetValue<string>() == "start_listening" ? new JsonArray() : null;
        session.Controller.RetryInterval = TimeSpan.FromSeconds(5_000_000);
        session.Server.CloseClient();
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller is { IsConnected: false, Status: HomeBlaze.Abstractions.ServiceStatus.Error });

        // Act
        session.Controller.ServerUrl = other.Url.ToString();
        await session.Controller.ApplyConfigurationAsync(CancellationToken.None);

        // Assert
        await other.ReadRequestAsync("start_listening");
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller.IsConnected);
    }

    [Fact]
    public async Task WhenConfigurationIsSavedWithTheSameServerUrl_ThenTheConnectionAndItsReadingsStay()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(MatterNodeBuilder.CreateLight().Build());
        var light = (MatterOnOffLight)session.Controller.Nodes[7].Devices[1];
        await session.Server.ReadRequestAsync("start_listening");
        var connectionChanges = 0;
        session.Controller.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(MatterController.IsConnected))
            {
                Interlocked.Increment(ref connectionChanges);
            }
        };

        // Act
        session.Controller.RetryInterval = TimeSpan.FromSeconds(10);
        await session.Controller.ApplyConfigurationAsync(CancellationToken.None);
        await session.SendAndWaitAsync("attribute_updated", new JsonArray(7, "1/6/0", false));

        // Assert
        Assert.False(light.IsOn);
        Assert.True(session.Controller.IsConnected);
        Assert.Equal(0, connectionChanges);
        var commands = new List<string>();
        while (session.Server.Requests.Reader.TryRead(out var request))
        {
            commands.Add(request["command"]!.GetValue<string>());
        }

        Assert.DoesNotContain("start_listening", commands);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenConfigurationIsSavedDuringARetryWait_ThenTheControllerConnectsAtOnce(bool changesRetryInterval)
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(MatterNodeBuilder.CreateLight().Build());
        await session.Server.ReadRequestAsync("start_listening");
        session.Controller.RetryInterval = TimeSpan.FromDays(1);

        // A shutdown, unlike closing the client, lets the fake server accept the next connection.
        await session.Server.SendEventAsync("server_shutdown", new JsonObject());
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller is { IsConnected: false, Status: HomeBlaze.Abstractions.ServiceStatus.Error });

        // Act
        if (changesRetryInterval)
        {
            session.Controller.RetryInterval = TimeSpan.FromDays(2);
        }

        await session.Controller.ApplyConfigurationAsync(CancellationToken.None);

        // Assert
        await session.Server.ReadRequestAsync("start_listening");
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller.IsConnected);
    }

    [Fact]
    public async Task WhenControllerStartsAgainAfterAStop_ThenItAppliesAFreshSnapshot()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(MatterNodeBuilder.CreateLight().Build());
        var light = (MatterOnOffLight)session.Controller.Nodes[7].Devices[1];
        await session.Controller.StopAsync(CancellationToken.None);
        var switchedOff = MatterNodeBuilder.CreateLight().Attribute(1, OnOff.Id, OnOff.Attributes.OnOff, false).Build();
        session.Server.Handler = request => request["command"]!.GetValue<string>() == "start_listening" ? new JsonArray(switchedOff.DeepClone()) : null;

        // Act
        await session.Controller.StartAsync(CancellationToken.None);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller.IsConnected && light.IsConnected && light.IsOn == false);
        Assert.Same(light, session.Controller.Nodes[7].Devices[1]);
    }

    [Fact]
    public async Task WhenControllerStops_ThenNodesReportDisconnectedAndKeepTheirReadings()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(MatterNodeBuilder.CreateLight().Build());
        var node = session.Controller.Nodes[7];
        var light = (MatterOnOffLight)node.Devices[1];
        var serverVersion = session.Controller.ServerVersion;

        // Act
        await session.Controller.StopAsync(CancellationToken.None);

        // Assert
        Assert.False(session.Controller.IsConnected);
        Assert.Equal(HomeBlaze.Abstractions.ServiceStatus.Stopped, session.Controller.Status);
        Assert.False(node.IsConnected);
        Assert.False(light.IsConnected);
        Assert.True(light.IsOn);
        Assert.Equal(serverVersion, session.Controller.ServerVersion);
    }

    [Fact]
    public async Task WhenTheConnectionLoopFailsUnexpectedly_ThenTheErrorIsLoggedAndShown()
    {
        // Arrange: a subscriber throws when the controller reports itself disconnected
        var logger = new RecordingLogger<MatterController>();
        await using var session = await MatterTestSession.StartAsync(logger);
        session.Controller.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(MatterController.IsConnected) && !session.Controller.IsConnected)
            {
                throw new NotSupportedException("subscriber");
            }
        };

        // Act
        session.Server.CloseClient();
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller.StatusMessage?.Contains("stopped connecting", StringComparison.Ordinal) == true);

        // Assert
        Assert.Equal(HomeBlaze.Abstractions.ServiceStatus.Error, session.Controller.Status);
        Assert.Contains("(NotSupportedException)", session.Controller.StatusMessage, StringComparison.Ordinal);
        Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Error && entry.Message.Contains("stopped connecting", StringComparison.Ordinal));
    }
}
