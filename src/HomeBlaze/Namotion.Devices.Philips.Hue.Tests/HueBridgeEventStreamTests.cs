using HomeBlaze.Abstractions;
using Namotion.Devices.Philips.Hue.Tests.Testing;
using Namotion.Interceptor.Testing;
using Xunit;

namespace Namotion.Devices.Philips.Hue.Tests;

public class HueBridgeEventStreamTests
{
    private static readonly TimeSpan PollingInterval = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(30);

    private readonly RecordingLogger<HueBridge> _logger = new();
    private readonly TimerTrackingTimeProvider _timeProvider = new();

    [Fact]
    public async Task WhenTheEventStreamReportsAChange_ThenTheLightIsUpdated()
    {
        // Arrange
        await using var fakeBridge = await FakeHueBridge.StartAsync();
        using var bridge = await StartConnectedBridgeAsync(fakeBridge);
        var light = Assert.Single(bridge.Lights.Values);
        Assert.False(light.IsOn);

        // Act
        fakeBridge.SendLightEvent(light, isOn: true);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => light.IsOn == true);
        Assert.True(bridge.IsEventStreamConnected);
        Assert.Null(bridge.EventStreamStatusMessage);
        Assert.Null(fakeBridge.EventStreamAcceptHeader);
        Assert.Equal(1, fakeBridge.PollCount);
    }

    [Fact]
    public async Task WhenThreePollsFailWhileTheEventStreamIsSilent_ThenTheBridgeReconnects()
    {
        // Arrange
        await using var fakeBridge = await FakeHueBridge.StartAsync();
        using var bridge = CreateBridge(fakeBridge);
        bridge.PollingInterval = RetryInterval;
        await StartAndWaitUntilConnectedAsync(bridge, fakeBridge, RetryInterval);

        // Act
        fakeBridge.FailsPolls = true;
        for (var poll = 2; poll <= 4; poll++)
        {
            await _timeProvider.FireTimerAsync(RetryInterval);
            await AsyncTestHelpers.WaitUntilAsync(() => fakeBridge.PollCount == poll);
        }

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => bridge.Status == ServiceStatus.Error, message: "The connection was not torn down.");
        Assert.False(bridge.IsConnected);
        Assert.False(bridge.IsEventStreamConnected);
        Assert.Null(bridge.EventStreamStatusMessage);

        fakeBridge.FailsPolls = false;
        await _timeProvider.FireTimerAsync(RetryInterval);
        await AsyncTestHelpers.WaitUntilAsync(() => bridge is { IsConnected: true, IsEventStreamConnected: true });
        Assert.Equal(2, fakeBridge.EventStreamRequestCount);
    }

    [Fact]
    public async Task WhenTheServiceStopsWhileTheEventStreamIsSilent_ThenItStops()
    {
        // Arrange
        await using var fakeBridge = await FakeHueBridge.StartAsync();
        using var bridge = await StartConnectedBridgeAsync(fakeBridge);

        // Act
        await bridge.StopAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(ServiceStatus.Stopped, bridge.Status);
        Assert.False(bridge.IsConnected);
        Assert.False(bridge.IsEventStreamConnected);
        Assert.Null(bridge.EventStreamStatusMessage);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenTheEventStreamEnds_ThenItReconnectsAndFetchesAMissedChange(bool isAborted)
    {
        // Arrange
        await using var fakeBridge = await FakeHueBridge.StartAsync();
        using var bridge = await StartConnectedBridgeAsync(fakeBridge);
        var light = Assert.Single(bridge.Lights.Values);

        // Act
        fakeBridge.EndEventStream(isAborted);
        await AsyncTestHelpers.WaitUntilAsync(() => bridge.EventStreamStatusMessage is not null);
        var wasConnected = bridge.IsConnected;
        var wasEventStreamConnected = bridge.IsEventStreamConnected;

        await AsyncTestHelpers.WaitUntilAsync(
            () => fakeBridge.PollCount == 2, message: "The bridge was not polled when the event stream was lost.");
        await _timeProvider.WaitForTimerAsync(PollingInterval);
        fakeBridge.IsLightOn = true;
        await _timeProvider.FireTimerAsync(RetryInterval);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => light.IsOn == true);
        Assert.True(wasConnected);
        Assert.False(wasEventStreamConnected);
        Assert.True(bridge.IsConnected);
        Assert.True(bridge.IsEventStreamConnected);
        Assert.Null(bridge.EventStreamStatusMessage);
        Assert.Equal(3, fakeBridge.PollCount);
    }

    [Fact]
    public async Task WhenTheEventStreamIsRefused_ThenPollsContinue()
    {
        // Arrange
        await using var fakeBridge = await FakeHueBridge.StartAsync();
        fakeBridge.RefusesEventStream = true;
        using var bridge = CreateBridge(fakeBridge);
        await bridge.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => bridge.EventStreamStatusMessage is not null);

        // Act
        await _timeProvider.WaitForTimerAsync(PollingInterval);
        fakeBridge.IsLightOn = true;
        await _timeProvider.FireTimerAsync(PollingInterval);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => bridge.Lights.Values.Single().IsOn == true);
        Assert.True(bridge.IsConnected);
        Assert.Equal(ServiceStatus.Running, bridge.Status);
        Assert.False(bridge.IsEventStreamConnected);
        Assert.Contains("503", bridge.EventStreamStatusMessage);
    }

    [Fact]
    public async Task WhenTheEventStreamConnectsAfterARefusal_ThenAMissedChangeIsFetched()
    {
        // Arrange
        await using var fakeBridge = await FakeHueBridge.StartAsync();
        fakeBridge.RefusesEventStream = true;
        using var bridge = CreateBridge(fakeBridge);
        await bridge.StartAsync(CancellationToken.None);
        await _timeProvider.WaitForTimerAsync(RetryInterval);
        await _timeProvider.WaitForTimerAsync(PollingInterval);

        // Act
        fakeBridge.RefusesEventStream = false;
        fakeBridge.IsLightOn = true;
        await _timeProvider.FireTimerAsync(RetryInterval);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => bridge.Lights.Values.Single().IsOn == true);
        Assert.True(bridge.IsEventStreamConnected);
        Assert.Null(bridge.EventStreamStatusMessage);
        Assert.Equal(2, fakeBridge.PollCount);
    }

    [Fact]
    public async Task WhenAnEventStreamOfAtLeastTheRetryIntervalEnds_ThenItReconnectsAtOnce()
    {
        // Arrange
        await using var fakeBridge = await FakeHueBridge.StartAsync();
        using var bridge = await StartConnectedBridgeAsync(fakeBridge);
        _timeProvider.Advance(RetryInterval);

        // Act
        fakeBridge.EndEventStream();

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => fakeBridge.EventStreamRequestCount == 2 && bridge.IsEventStreamConnected);
    }

    [Fact]
    public async Task WhenTheEventStreamEndsAtOnce_ThenItIsRequestedOncePerRetryInterval()
    {
        // Arrange
        await using var fakeBridge = await FakeHueBridge.StartAsync();
        fakeBridge.EndsEventStreamAtOnce = true;
        using var bridge = CreateBridge(fakeBridge);

        // Act
        await bridge.StartAsync(CancellationToken.None);
        await _timeProvider.WaitForTimerAsync(RetryInterval);
        var firstCount = fakeBridge.EventStreamRequestCount;
        _timeProvider.Advance(RetryInterval);
        await AsyncTestHelpers.WaitUntilAsync(() => fakeBridge.EventStreamRequestCount > firstCount);
        await _timeProvider.WaitForTimerAsync(RetryInterval);

        // Assert
        Assert.Equal(1, firstCount);
        Assert.Equal(2, fakeBridge.EventStreamRequestCount);
    }

    [Theory]
    [InlineData("<html></html>")]
    [InlineData("""[{"data":null}]""")]
    [InlineData("")]
    public async Task WhenALineIsUnreadable_ThenLaterEventsAreStillApplied(string line)
    {
        // Arrange
        await using var fakeBridge = await FakeHueBridge.StartAsync();
        using var bridge = await StartConnectedBridgeAsync(fakeBridge);
        var light = Assert.Single(bridge.Lights.Values);

        // Act
        fakeBridge.SendLine(line);
        fakeBridge.SendLightEvent(light, isOn: true);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => light.IsOn == true);
        Assert.Equal(1, fakeBridge.EventStreamRequestCount);
        Assert.Equal(line.Length == 0 ? 0 : 1, _logger.Warnings.Count);
    }

    [Fact]
    public async Task WhenAPollFails_ThenTheNextOneFollowsAfterTheShorterRetryInterval()
    {
        // Arrange
        await using var fakeBridge = await FakeHueBridge.StartAsync();
        using var bridge = await StartConnectedBridgeAsync(fakeBridge);

        // Act
        fakeBridge.FailsPolls = true;
        await _timeProvider.FireTimerAsync(PollingInterval);
        await _timeProvider.WaitForTimerAsync(RetryInterval);
        var messageAfterFailure = bridge.StatusMessage;
        fakeBridge.FailsPolls = false;
        _timeProvider.Advance(RetryInterval);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => bridge.StatusMessage is null);
        await _timeProvider.WaitForTimerAsync(PollingInterval);
        Assert.Contains("1 of 3", messageAfterFailure);
        Assert.Equal(3, fakeBridge.PollCount);
        Assert.True(bridge.IsConnected);
    }

    private HueBridge CreateBridge(FakeHueBridge fakeBridge) =>
        new(_logger, HueBridgeIdentity.CreateHandler, () => [], _timeProvider)
        {
            BridgeId = FakeHueBridge.BridgeId,
            AppKey = "test-key",
            HostAddress = fakeBridge.HostAddress,
            PollingInterval = PollingInterval,
            RetryInterval = RetryInterval
        };

    private async Task<HueBridge> StartConnectedBridgeAsync(FakeHueBridge fakeBridge)
    {
        var bridge = CreateBridge(fakeBridge);
        await StartAndWaitUntilConnectedAsync(bridge, fakeBridge, PollingInterval);
        return bridge;
    }

    /// <summary>
    /// Starts the bridge and waits until its event stream is connected and it waits for the second poll.
    /// </summary>
    private async Task StartAndWaitUntilConnectedAsync(HueBridge bridge, FakeHueBridge fakeBridge, TimeSpan pollingInterval)
    {
        await bridge.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(
            () => bridge.IsEventStreamConnected && fakeBridge.EventStreamRequestCount == 1);
        await _timeProvider.WaitForTimerAsync(pollingInterval);
        Assert.Equal(1, fakeBridge.PollCount);
    }
}
