using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Testing;

namespace Namotion.Devices.Matter.Tests;

/// <summary>The connection loop of the controller, in situations it cannot handle as a lost connection.</summary>
public class MatterControllerLoopTests
{
    [Fact]
    public async Task WhenTheRetryIntervalIsLongerThanAWaitCanBe_ThenTheControllerStillWaitsAndConnectsAfterAnApply()
    {
        // Arrange
        await using var other = await ThreadBorderRouterTestSession.CreateAsync(null);
        await using var session = await ThreadBorderRouterTestSession.StartAsync(null);
        session.Controller.RetryInterval = TimeSpan.FromDays(60);
        session.Server.CloseClient();
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller is { IsConnected: false, Status: HomeBlaze.Abstractions.ServiceStatus.Error });

        // Act
        session.Controller.ServerUrl = other.Server.Url.ToString();
        await session.Controller.ApplyConfigurationAsync(CancellationToken.None);

        // Assert
        await other.Server.ReadRequestAsync("start_listening").WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller.IsConnected);
    }

    [Fact]
    public async Task WhenTheConnectionLoopFailsUnexpectedly_ThenTheErrorIsLoggedAndShown()
    {
        // Arrange: a subscriber throws when the controller reports itself disconnected
        await using var session = await ThreadBorderRouterTestSession.StartAsync(null);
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
        Assert.Contains(session.Logger.Entries, entry => entry.Level == LogLevel.Error && entry.Text.Contains("stopped connecting", StringComparison.Ordinal));
    }
}
