using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Testing;
using Namotion.Matter.Tests.Server;

namespace Namotion.Devices.Matter.Tests;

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
