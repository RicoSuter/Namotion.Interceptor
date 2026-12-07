using Namotion.Devices.Shelly.Tests.Testing;
using Namotion.Interceptor.Testing;
using Xunit;

namespace Namotion.Devices.Shelly.Tests;

public sealed class ShellyWebSocketClientTests : IAsyncLifetime
{
    private const string Password = "correct";

    private readonly FakeShellyServer _server = new();
    private readonly TestHttpClientFactory _httpClientFactory = new();
    private readonly RecordingLogger<ShellyDevice> _logger = new();
    private readonly CancellationTokenSource _cancellation = new();
    private readonly ShellyDevice _device;
    private readonly ShellyWebSocketClient _client;
    private Task _runTask = Task.CompletedTask;
    private ShellyDevice? _otherDevice;
    private Task _otherRunTask = Task.CompletedTask;

    public ShellyWebSocketClientTests()
    {
        _device = new ShellyDevice(_httpClientFactory, _logger) { HostAddress = _server.HostAddress };
        _client = new ShellyWebSocketClient(_device, _logger, reconnectDelay: TimeSpan.FromMilliseconds(20));
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await _cancellation.CancelAsync();
        await _runTask.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
        await _otherRunTask.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
        _otherDevice?.Dispose();
        _device.Dispose();
        _httpClientFactory.Dispose();
        await _server.DisposeAsync();
        _cancellation.Dispose();
    }

    private void Start(string? password)
    {
        _device.Password = password;
        _runTask = _client.RunAsync(_cancellation.Token);
    }

    /// <summary>Connects a second subject of the same device, as another instance of the application would.</summary>
    private ShellyDevice StartOtherSubject()
    {
        _otherDevice = new ShellyDevice(_httpClientFactory, _logger) { HostAddress = _server.HostAddress };
        _otherRunTask = new ShellyWebSocketClient(_otherDevice, _logger, reconnectDelay: TimeSpan.FromMilliseconds(20)).RunAsync(_cancellation.Token);
        return _otherDevice;
    }

    private int CountExecuted() => _server.Executed.Count(entry => entry == "Shelly.GetStatus");

    [Theory]
    [InlineData(null)]
    [InlineData(Password)]
    public async Task WhenTheStatusIsReceived_ThenTheWebSocketIsShownAsConnected(string? password)
    {
        // Arrange
        _server.Password = password;

        // Act
        Start(password);
        await AsyncTestHelpers.WaitUntilAsync(() => _device.IsWebSocketConnected);

        // Assert
        Assert.Null(_device.WebSocketStatusMessage);
        Assert.Equal(1, CountExecuted());
    }

    [Fact]
    public async Task WhenTheDeviceThrottlesTheWebSocket_ThenItIsShownAsNotConnectedWithTheReason()
    {
        // Arrange
        _server.Password = Password;
        _server.ThrottleNextRequests(1);

        // Act
        Start(Password);
        await AsyncTestHelpers.WaitUntilAsync(() => _device.WebSocketStatusMessage is not null);

        // Assert
        Assert.False(_device.IsWebSocketConnected);
        Assert.Contains("429", _device.WebSocketStatusMessage);
    }

    [Fact]
    public async Task WhenTheWebSocketPasswordIsRejected_ThenItIsShownAsNotConnectedWithTheReason()
    {
        // Arrange: without another connection attempt, only the failed one can show the reason.
        _server.Password = Password;
        _device.Password = "wrong";
        var client = new ShellyWebSocketClient(_device, _logger, reconnectDelay: Timeout.InfiniteTimeSpan);

        // Act
        _runTask = client.RunAsync(_cancellation.Token);
        await AsyncTestHelpers.WaitUntilAsync(() => _device.WebSocketStatusMessage is not null);

        // Assert
        Assert.False(_device.IsWebSocketConnected);
        Assert.Contains("rejected the password", _device.WebSocketStatusMessage);
        Assert.DoesNotContain("wrong", _device.WebSocketStatusMessage);
    }

    [Fact]
    public async Task WhenTheWebSocketConnectionIsLost_ThenItIsShownAsNotConnectedUntilItIsBack()
    {
        // Arrange
        Start(null);
        await AsyncTestHelpers.WaitUntilAsync(() => _device.IsWebSocketConnected);

        // Act
        _server.IsWebSocketRefused = true;
        _server.AbortWebSockets();
        await AsyncTestHelpers.WaitUntilAsync(() => !_device.IsWebSocketConnected && _device.WebSocketStatusMessage is not null);
        var message = _device.WebSocketStatusMessage;
        _server.IsWebSocketRefused = false;
        await AsyncTestHelpers.WaitUntilAsync(() => _device.IsWebSocketConnected);

        // Assert
        Assert.NotNull(message);
        Assert.Null(_device.WebSocketStatusMessage);
        Assert.Equal(2, CountExecuted());
    }

    [Theory]
    [InlineData("1.7.6")]
    [InlineData("2.0.1")]
    public async Task WhenPasswordIsCorrect_ThenStatusAndNotificationsAreReceived(string version)
    {
        // Arrange
        _server.Version = version;
        _server.Password = Password;

        // Act
        Start(Password);
        await AsyncTestHelpers.WaitUntilAsync(() => _device.Switches.Length == 1);
        await _server.PushAsync("""{ "method": "NotifyStatus", "params": { "switch:0": { "id": 0, "output": true } } }""");
        await AsyncTestHelpers.WaitUntilAsync(() => _device.Switches[0].IsOn == true);

        // Assert
        Assert.Equal(2, _server.WebSocketFrames.Count);
        Assert.False(_server.WebSocketFrames[0].TryGetProperty("auth", out _));
        Assert.Equal(0, _server.FailedAuthentications);
    }

    [Fact]
    public async Task WhenTwoSubjectsConnectToTheSameDevice_ThenBothReceiveNotifications()
    {
        // Arrange
        Start(null);
        var otherDevice = StartOtherSubject();
        await AsyncTestHelpers.WaitUntilAsync(() => _device.Switches.Length == 1 && otherDevice.Switches.Length == 1);

        // Act
        await _server.PushAsync("""{ "method": "NotifyStatus", "params": { "switch:0": { "id": 0, "output": true } } }""");

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => _device.Switches[0].IsOn == true && otherDevice.Switches[0].IsOn == true);
    }

    [Fact]
    public async Task WhenTheSameSubjectConnectsAgain_ThenItKeepsItsClientName()
    {
        // Arrange
        using var firstCancellation = new CancellationTokenSource();
        var firstRunTask = _client.RunAsync(firstCancellation.Token);
        await AsyncTestHelpers.WaitUntilAsync(() => CountExecuted() == 1);
        await firstCancellation.CancelAsync();
        await firstRunTask.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);

        // Act
        var client = new ShellyWebSocketClient(_device, _logger, reconnectDelay: TimeSpan.FromMilliseconds(20));
        _runTask = client.RunAsync(_cancellation.Token);
        await AsyncTestHelpers.WaitUntilAsync(() => CountExecuted() == 2);

        // Assert
        var sources = _server.WebSocketFrames.Select(frame => frame.GetProperty("src").GetString()).Distinct().ToArray();
        var source = Assert.Single(sources);
        Assert.Matches("^HomeBlaze-[0-9a-f]{8}$", source);
    }

    [Fact]
    public async Task WhenTwoSubjectsConnectToTheSameDevice_ThenTheyUseDifferentClientNames()
    {
        // Act
        Start(null);
        StartOtherSubject();
        await AsyncTestHelpers.WaitUntilAsync(() => CountExecuted() == 2);

        // Assert
        var sources = _server.WebSocketFrames.Select(frame => frame.GetProperty("src").GetString()).Distinct().ToArray();
        Assert.Equal(2, sources.Length);
        Assert.All(sources, source => Assert.Matches("^HomeBlaze-[0-9a-f]{8}$", source));
    }

    [Fact]
    public async Task WhenTheNonceContainsPlusAndSlash_ThenTheWebSocketConnects()
    {
        // Arrange
        _server.Password = Password;
        _server.IsNonceWithBase64Symbols = true;

        // Act
        Start(Password);
        await AsyncTestHelpers.WaitUntilAsync(() => _device.IsWebSocketConnected);

        // Assert
        Assert.Null(_device.WebSocketStatusMessage);
        Assert.Equal(1, CountExecuted());
        Assert.Equal(0, _server.FailedAuthentications);
        Assert.Contains("+/+/", _server.WebSocketFrames[1].GetProperty("auth").GetProperty("nonce").GetString());
    }

    [Fact]
    public async Task WhenConnectionIsLost_ThenItAuthenticatesAgainWithANewChallenge()
    {
        // Arrange
        _server.Password = Password;
        Start(Password);
        await AsyncTestHelpers.WaitUntilAsync(() => CountExecuted() == 1);

        // Act
        _server.ExpireNonces();
        _server.AbortWebSockets();
        await AsyncTestHelpers.WaitUntilAsync(() => CountExecuted() == 2);

        // Assert
        Assert.Equal(2, _server.IssuedNonceCount);
        Assert.Equal(0, _server.FailedAuthentications);
    }

    [Fact]
    public async Task WhenPasswordIsWrong_ThenItIsTriedOnceAndChangingItConnects()
    {
        // Arrange
        _server.Password = Password;
        Start("wrong");
        await AsyncTestHelpers.WaitUntilAsync(() => _server.FailedAuthentications == 1 && _server.WebSocketCount == 0);

        // Act: many reconnect delays pass without another connection.
        await Assert.ThrowsAsync<TimeoutException>(() => AsyncTestHelpers.WaitUntilAsync(
            () => _server.Requests.Count > 1, TimeSpan.FromMilliseconds(500)));
        _device.Password = Password;
        await _device.ApplyConfigurationAsync();
        await AsyncTestHelpers.WaitUntilAsync(() => CountExecuted() == 1);

        // Assert
        Assert.Equal(1, _server.FailedAuthentications);
        Assert.Contains(_logger.Warnings, warning => warning.Contains("WebSocket"));
        Assert.DoesNotContain("wrong\"", string.Join('\n', _logger.Entries));
    }

    [Fact]
    public async Task WhenDeviceThrottles_ThenNoFurtherConnectionIsOpenedDuringThePause()
    {
        // Arrange
        _server.Password = Password;
        _server.ThrottleNextRequests(1);

        // Act
        Start(Password);
        await AsyncTestHelpers.WaitUntilAsync(() => _server.WebSocketFrames.Count == 1 && _server.WebSocketCount == 0);

        // Assert
        await Assert.ThrowsAsync<TimeoutException>(() => AsyncTestHelpers.WaitUntilAsync(
            () => _server.Requests.Count > 1, TimeSpan.FromMilliseconds(500)));
        Assert.Equal(0, _server.FailedAuthentications);
    }

    [Fact]
    public async Task WhenHttpRejectedThePassword_ThenWebSocketDoesNotTryItToo()
    {
        // Arrange
        _server.Password = Password;
        _device.Password = "wrong";
        await Assert.ThrowsAnyAsync<HttpRequestException>(() => new ShellyCover(_device, 0).StopAsync(CancellationToken.None));

        // Act
        Start("wrong");
        await AsyncTestHelpers.WaitUntilAsync(() => _device.WebSocketStatusMessage is not null);

        // Assert
        await Assert.ThrowsAsync<TimeoutException>(() => AsyncTestHelpers.WaitUntilAsync(
            () => _server.Requests.Any(request => request.IsWebSocketUpgrade), TimeSpan.FromMilliseconds(500)));
        Assert.Equal(1, _server.FailedAuthentications);
        Assert.False(_device.IsWebSocketConnected);
        Assert.Contains("rejected the password", _device.WebSocketStatusMessage);
    }

    [Fact]
    public async Task WhenDeviceRedirectsTheUpgrade_ThenTheOtherHostIsNotContacted()
    {
        // Arrange
        await using var otherServer = new FakeShellyServer { Password = "other" };
        _server.RedirectLocation = "http://" + otherServer.HostAddress;

        // Act
        Start(Password);
        await AsyncTestHelpers.WaitUntilAsync(() => _server.Requests.Count > 2);

        // Assert
        Assert.Empty(otherServer.Requests);
    }

    [Fact]
    public async Task WhenDeviceChallengesEveryFrame_ThenOnlyOneChallengeIsAnswered()
    {
        // Arrange
        _server.Password = Password;
        _server.IsWebSocketAlwaysChallenging = true;

        // Act
        Start(Password);
        await AsyncTestHelpers.WaitUntilAsync(() => _server.WebSocketFrames.Count >= 2);

        // Assert
        await Assert.ThrowsAsync<TimeoutException>(() => AsyncTestHelpers.WaitUntilAsync(
            () => _server.WebSocketFrames.Count > 2, TimeSpan.FromMilliseconds(500)));
    }
}
