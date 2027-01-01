using HomeBlaze.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Namotion.Devices.Shelly.Tests.Testing;
using Namotion.Interceptor.Testing;
using Xunit;

namespace Namotion.Devices.Shelly.Tests.Authentication;

public sealed class ShellyDeviceAuthenticationTests : IAsyncLifetime
{
    private const string Password = "correct horse \"bättery\" staple";

    private readonly FakeShellyServer _server = new();
    private readonly TestHttpClientFactory _httpClientFactory = new();
    private readonly RecordingLogger<ShellyDevice> _logger = new();
    private readonly FakeTimeProvider _timeProvider = new();
    private readonly ShellyDevice _device;

    public ShellyDeviceAuthenticationTests()
    {
        _device = new ShellyDevice(_httpClientFactory, _logger)
        {
            TimeProvider = _timeProvider,
            HostAddress = _server.HostAddress,
            PollingInterval = TimeSpan.FromMilliseconds(20),
            RetryInterval = TimeSpan.FromMilliseconds(20)
        };
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        _server.CommandGate?.TrySetResult();
        await _device.StopAsync(CancellationToken.None);
        _device.Dispose();
        _httpClientFactory.Dispose();
        await _server.DisposeAsync();
    }

    // The status and its message are set one after the other, and a retry replaces both, so they are awaited together.
    private Task WaitForErrorAsync(string message) => AsyncTestHelpers.WaitUntilAsync(() =>
        _device.StatusMessage?.Contains(message, StringComparison.Ordinal) == true && _device.Status == ServiceStatus.Error);

    [Theory]
    [InlineData("1.0.2")]
    [InlineData("1.7.6")]
    [InlineData("2.0.0")]
    [InlineData("2.2.2-beta1")]
    public async Task WhenPasswordIsCorrect_ThenDeviceConnectsAndReadsComponentsOverHttpAndWebSocket(string version)
    {
        // Arrange
        _server.Version = version;
        _server.Password = Password;
        _device.Password = Password;

        // Act
        await _device.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() =>
            _device is { IsConnected: true, Status: ServiceStatus.Running, Covers.Length: 1 } &&
            _server.Executed.Any(entry => entry.StartsWith("/rpc/Shelly.GetComponents", StringComparison.Ordinal)) &&
            _server.Executed.Contains("Shelly.GetStatus"));

        // Assert
        Assert.Null(_device.StatusMessage);
        Assert.Equal(0, _server.FailedAuthentications);
    }

    [Theory]
    [InlineData("1.7.6")]
    [InlineData("2.0.1")]
    public async Task WhenDeviceIsConnected_ThenEveryCommandIsAuthenticatedAndSentOnce(string version)
    {
        // Arrange
        _server.Version = version;
        _server.Password = Password;
        _device.Password = Password;
        var cover = new ShellyCover(_device, 0);
        var relay = new ShellySwitch(_device, 0);

        // Act
        await cover.OpenAsync(CancellationToken.None);
        await cover.CloseAsync(CancellationToken.None);
        await cover.StopAsync(CancellationToken.None);
        await cover.SetPositionAsync(0.25m, CancellationToken.None);
        await relay.TurnOnAsync(CancellationToken.None);
        await relay.TurnOffAsync(CancellationToken.None);

        // Assert
        Assert.Equal(
            [
                "/rpc/Cover.Open?id=0", "/rpc/Cover.Close?id=0", "/rpc/Cover.Stop?id=0", "/rpc/Cover.GoToPosition?id=0&pos=75",
                "/rpc/Switch.Set?id=0&on=true", "/rpc/Switch.Set?id=0&on=false"
            ],
            _server.Executed);

        // Only the first command needs a challenge; the others use its nonce again.
        Assert.Equal(7, _server.CommandRequests.Count);
        Assert.Equal(1, _server.IssuedNonceCount);
        Assert.Equal(0, _server.FailedAuthentications);
    }

    [Fact]
    public async Task WhenPasswordIsWrong_ThenStatusSaysSoAndPasswordIsNotTriedAgain()
    {
        // Arrange
        _server.Password = Password;
        _device.Password = "wrong";

        // Act
        await _device.StartAsync(CancellationToken.None);
        await WaitForErrorAsync("rejected the password");

        // Assert: many retry intervals pass without another attempt.
        await Assert.ThrowsAsync<TimeoutException>(() => AsyncTestHelpers.WaitUntilAsync(
            () => _server.FailedAuthentications > 1 || _device.IsConnected, TimeSpan.FromMilliseconds(500)));
        Assert.Equal(1, _server.FailedAuthentications);
        Assert.Empty(_server.WebSocketFrames);
    }

    [Fact]
    public async Task WhenPasswordWasRejected_ThenCommandFailsWithoutReachingTheDevice()
    {
        // Arrange
        _server.Password = Password;
        _device.Password = "wrong";
        var cover = new ShellyCover(_device, 0);
        await Assert.ThrowsAnyAsync<HttpRequestException>(() => cover.OpenAsync(CancellationToken.None));
        var requestCount = _server.Requests.Count;

        // Act
        var exception = await Assert.ThrowsAnyAsync<HttpRequestException>(() => cover.CloseAsync(CancellationToken.None));

        // Assert
        Assert.Contains("rejected the password", exception.Message);
        Assert.Equal(requestCount, _server.Requests.Count);
        Assert.Equal(1, _server.FailedAuthentications);
        Assert.Empty(_server.Executed);
    }

    [Fact]
    public async Task WhenPasswordIsMissing_ThenStatusSaysSoAndNoProtectedRequestIsSent()
    {
        // Arrange
        _server.Password = Password;

        // Act
        await _device.StartAsync(CancellationToken.None);
        await WaitForErrorAsync("requires a password");
        await AsyncTestHelpers.WaitUntilAsync(() => _server.Requests.Count(request => request.Target == "/shelly") > 3);

        // Assert
        Assert.All(_server.Requests, request => Assert.Equal("/shelly", request.Target));
    }

    [Fact]
    public async Task WhenPasswordIsMissing_ThenCommandSaysSoAndIsSentOnce()
    {
        // Arrange
        _server.Password = Password;

        // Act
        var exception = await Assert.ThrowsAnyAsync<HttpRequestException>(
            () => new ShellyCover(_device, 0).OpenAsync(CancellationToken.None));

        // Assert
        Assert.Contains("requires a password", exception.Message);
        Assert.Single(_server.CommandRequests);
    }

    [Fact]
    public async Task WhenFirmwareLeavesQueryOutOfDigest_ThenStatusAsksForUpdateAndNoPasswordIsSent()
    {
        // Arrange
        _server.Version = "1.0.1";
        _server.Password = Password;
        _device.Password = Password;

        // Act
        await _device.StartAsync(CancellationToken.None);
        await WaitForErrorAsync("1.0.2");

        // Assert
        Assert.DoesNotContain(_server.Requests, request => request.Authorization is not null);
    }

    [Fact]
    public async Task WhenPasswordIsCorrectedWhileRunning_ThenDeviceConnectsAtOnce()
    {
        // Arrange
        _server.Password = Password;
        _device.Password = "wrong";
        await _device.StartAsync(CancellationToken.None);
        await WaitForErrorAsync("rejected the password");

        // Act
        _device.Password = Password;
        await _device.ApplyConfigurationAsync();
        await AsyncTestHelpers.WaitUntilAsync(() =>
            _device is { IsConnected: true, Status: ServiceStatus.Running } && _server.Executed.Contains("Shelly.GetStatus"));

        // Assert
        Assert.Null(_device.StatusMessage);
        Assert.Equal(1, _server.FailedAuthentications);
    }

    [Fact]
    public async Task WhenPasswordIsSetButTheDeviceRequiresNone_ThenStatusSaysSoAndItIsNotPolled()
    {
        // Arrange: a password that was forgotten on the device would look like a protected device.
        _device.Password = Password;

        // Act
        await _device.StartAsync(CancellationToken.None);
        await WaitForErrorAsync("authentication is disabled on the device");
        await AsyncTestHelpers.WaitUntilAsync(() => _server.Requests.Count(request => request.Target == "/shelly") > 2);

        // Assert
        Assert.False(_device.IsConnected);
        Assert.All(_server.Requests, request => Assert.Equal("/shelly", request.Target));
    }

    [Fact]
    public async Task WhenPasswordIsRejectedAfterDeviceWasConnected_ThenComponentsAreKept()
    {
        // Arrange
        _server.Password = Password;
        _device.Password = Password;
        await _device.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => _device is { IsConnected: true, EnergyMeter: not null });
        var energyMeter = _device.EnergyMeter;

        // Act
        _server.Password = "changed on the device";
        _server.ExpireNonces();
        await WaitForErrorAsync("rejected the password");
        await _device.ApplyConfigurationAsync();
        await AsyncTestHelpers.WaitUntilAsync(() => _server.Requests.Count(request => request.Target == "/shelly") > 1);
        await WaitForErrorAsync("rejected the password");

        // Assert
        Assert.False(_device.IsConnected);
        Assert.Same(energyMeter, _device.EnergyMeter);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(Password)]
    public async Task WhenConnectionDropsAfterCommandWasExecuted_ThenCommandIsNotRepeated(string? password)
    {
        // Arrange: the first command leaves a pooled connection, on which .NET would silently send a GET again.
        _server.Password = password;
        _device.Password = password;
        var cover = new ShellyCover(_device, 0);
        await cover.StopAsync(CancellationToken.None);
        _server.IsCommandDroppedAfterExecution = true;

        // Act
        await Assert.ThrowsAnyAsync<HttpRequestException>(() => cover.OpenAsync(CancellationToken.None));
        await Assert.ThrowsAnyAsync<HttpRequestException>(() => new ShellySwitch(_device, 0).TurnOnAsync(CancellationToken.None));

        // Assert
        Assert.Single(_server.Executed, "/rpc/Cover.Open?id=0");
        Assert.Single(_server.Executed, "/rpc/Switch.Set?id=0&on=true");
    }

    [Fact]
    public async Task WhenAnotherCommandGetsNoAnswer_ThenStopIsNotHeldBack()
    {
        // Arrange
        _server.Password = Password;
        _device.Password = Password;
        var cover = new ShellyCover(_device, 0);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _server.CommandGate = gate;
        var openTask = cover.OpenAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => _server.Executed.Count == 1);
        _server.CommandGate = null;

        // Act
        await cover.StopAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.False(openTask.IsCompleted);
        Assert.Equal(["/rpc/Cover.Open?id=0", "/rpc/Cover.Stop?id=0"], _server.Executed);
        gate.SetResult();
        await openTask;
        Assert.Equal(0, _server.FailedAuthentications);
    }

    private TaskCompletionSource DelayChallengeOf(string target)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _server.ChallengeDelay = request => request.Target == target ? gate.Task : Task.CompletedTask;
        return gate;
    }

    [Fact]
    public async Task WhenStopRunsBeforeTheChallengeOfOpenArrives_ThenOpenIsNotSentAgain()
    {
        // Arrange
        _server.Password = Password;
        _device.Password = Password;
        var cover = new ShellyCover(_device, 0);
        var gate = DelayChallengeOf("/rpc/Cover.Open?id=0");

        // Act
        var openTask = cover.OpenAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => _server.IssuedNonceCount == 1);
        await cover.StopAsync(CancellationToken.None);
        gate.SetResult();
        var exception = await Assert.ThrowsAnyAsync<HttpRequestException>(() => openTask);

        // Assert
        Assert.Contains("newer command", exception.Message);
        Assert.Equal(["/rpc/Cover.Stop?id=0"], _server.Executed);
    }

    [Fact]
    public async Task WhenOtherCommandsRunBeforeTheChallengeOfStopArrives_ThenStopIsStillSent()
    {
        // Arrange
        _server.Password = Password;
        _device.Password = Password;
        var cover = new ShellyCover(_device, 0);
        var gate = DelayChallengeOf("/rpc/Cover.Stop?id=0");

        // Act
        var stopTask = cover.StopAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => _server.IssuedNonceCount == 1);
        await cover.OpenAsync(CancellationToken.None);
        gate.SetResult();
        await stopTask;

        // Assert
        Assert.Equal(["/rpc/Cover.Open?id=0", "/rpc/Cover.Stop?id=0"], _server.Executed);
    }

    [Fact]
    public async Task WhenAnotherComponentGetsACommand_ThenADelayedCommandIsStillSent()
    {
        // Arrange
        _server.Password = Password;
        _device.Password = Password;
        var gate = DelayChallengeOf("/rpc/Switch.Set?id=0&on=true");

        // Act
        var turnOnTask = new ShellySwitch(_device, 0).TurnOnAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => _server.IssuedNonceCount == 1);
        await new ShellySwitch(_device, 1).TurnOnAsync(CancellationToken.None);
        await new ShellyCover(_device, 0).StopAsync(CancellationToken.None);
        gate.SetResult();
        await turnOnTask;

        // Assert
        Assert.Equal(3, _server.Executed.Count);
    }

    [Fact]
    public async Task WhenAPollIsThrottled_ThenStopStaysEnabledAndPollingRecoversOnTheSameWebSocket()
    {
        // Arrange
        _server.CoverState = "opening";
        _server.Password = Password;
        _device.Password = Password;
        await _device.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() =>
            _device is { IsConnected: true, Covers.Length: 1 } && _server.Executed.Contains("Shelly.GetStatus"));

        // Act
        _server.ThrottleNextRequests(1);
        await WaitForErrorAsync("429");
        var isStopEnabled = _device.Covers[0].Stop_IsEnabled;
        await _device.Covers[0].StopAsync(CancellationToken.None);
        _timeProvider.Advance(TimeSpan.FromSeconds(5));
        await AsyncTestHelpers.WaitUntilAsync(() => _device.Status == ServiceStatus.Running);

        // Assert
        Assert.True(isStopEnabled);
        Assert.True(_device.IsConnected);
        Assert.Null(_device.StatusMessage);
        Assert.Single(_server.Requests, request => request.IsWebSocketUpgrade);
        Assert.Single(_server.CommandRequests);
    }

    [Fact]
    public async Task WhenAPollIsThrottledWhileDisconnected_ThenStopIsEnabledAndWorks()
    {
        // Arrange
        _server.CoverState = "opening";
        _server.Password = Password;
        _device.Password = Password;
        await _device.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => _device is { IsConnected: true, Covers.Length: 1 });
        var cover = _device.Covers[0];
        _server.IsUnavailable = true;
        await AsyncTestHelpers.WaitUntilAsync(() => !_device.IsConnected);

        // Act
        _server.ThrottleNextRequests(1);
        _server.IsUnavailable = false;
        await WaitForErrorAsync("429");
        var isConnected = _device.IsConnected;
        var isStopEnabled = cover.Stop_IsEnabled;
        var isOpenEnabled = cover.Open_IsEnabled;
        await cover.StopAsync(CancellationToken.None);

        // Assert
        Assert.False(isConnected);
        Assert.True(isStopEnabled);
        Assert.False(isOpenEnabled);
        Assert.Contains("/rpc/Cover.Stop?id=0", _server.Executed);
    }

    [Fact]
    public async Task WhenPasswordIsCorrectedOnTheDevice_ThenSavingTheSettingsConnectsDuringThePause()
    {
        // Arrange
        _server.Password = "old";
        _device.Password = Password;
        await _device.StartAsync(CancellationToken.None);
        await WaitForErrorAsync("rejected the password");

        // Act
        _server.Password = Password;
        await _device.ApplyConfigurationAsync();
        await AsyncTestHelpers.WaitUntilAsync(() => _device is { IsConnected: true, Status: ServiceStatus.Running });

        // Assert
        Assert.Equal(1, _server.FailedAuthentications);
    }

    [Fact]
    public async Task WhenAnotherWrongPasswordIsSaved_ThenItIsTriedOnceAndItsFirstPauseIsLong()
    {
        // Arrange
        _server.Password = Password;
        _device.Password = "wrong 1";
        await _device.StartAsync(CancellationToken.None);
        await WaitForErrorAsync("rejected the password");

        // Act
        _device.Password = "wrong 2";
        await _device.ApplyConfigurationAsync();
        await AsyncTestHelpers.WaitUntilAsync(() => _server.FailedAuthentications == 2);
        await WaitForErrorAsync("rejected the password");
        _timeProvider.Advance(TimeSpan.FromSeconds(60));

        // Assert
        await Assert.ThrowsAsync<TimeoutException>(() => AsyncTestHelpers.WaitUntilAsync(
            () => _server.FailedAuthentications > 2, TimeSpan.FromMilliseconds(500)));
    }

    [Fact]
    public async Task WhenSettingsAreSavedDuringThrottling_ThenTheDeviceStaysConnected()
    {
        // Arrange
        _server.Password = Password;
        _device.Password = Password;
        await _device.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() =>
            _device is { IsConnected: true, Covers.Length: 1 } && _server.Executed.Contains("Shelly.GetStatus"));
        _server.ThrottleNextRequests(1);
        await WaitForErrorAsync("429");
        var deviceInfoCount = _server.Requests.Count(request => request.Target == "/shelly");

        // Act
        _device.Name = "Renamed";
        await _device.ApplyConfigurationAsync();
        await AsyncTestHelpers.WaitUntilAsync(() => _server.Requests.Count(request => request.Target == "/shelly") > deviceInfoCount);
        await WaitForErrorAsync("429");

        // Assert
        Assert.True(_device.IsConnected);
    }

    [Fact]
    public async Task WhenDeviceInfoIsRedirected_ThenTheOtherHostIsNotContacted()
    {
        // Arrange
        await using var otherServer = new FakeShellyServer();
        _server.RedirectLocation = "http://" + otherServer.HostAddress;
        _server.IsDeviceInfoRedirected = true;
        _device.Password = Password;

        // Act
        await _device.StartAsync(CancellationToken.None);
        await WaitForErrorAsync("redirected");

        // Assert
        Assert.False(_device.IsConnected);
        Assert.Empty(otherServer.Requests);
    }

    [Fact]
    public async Task WhenHostAndPasswordChange_ThenBothApplyTogether()
    {
        // Arrange
        await using var newServer = new FakeShellyServer { Password = "new password" };
        _server.Password = Password;
        _device.Password = Password;
        var cover = new ShellyCover(_device, 0);
        await cover.StopAsync(CancellationToken.None);

        // Act
        _device.HostAddress = newServer.HostAddress;
        await cover.StopAsync(CancellationToken.None);
        _device.Password = "new password";
        await cover.StopAsync(CancellationToken.None);
        var requestsBeforeApply = newServer.Requests.Count;
        await _device.ApplyConfigurationAsync();
        await cover.StopAsync(CancellationToken.None);

        // Assert
        Assert.Equal(0, requestsBeforeApply);
        Assert.Equal(3, _server.Executed.Count);
        Assert.Single(newServer.Executed);
        Assert.Equal(0, _server.FailedAuthentications + newServer.FailedAuthentications);
    }

    [Fact]
    public async Task WhenDeviceWronglyReportsDisabledAuthenticationAfterARejection_ThenNoCommandTriesThePassword()
    {
        // Arrange
        _server.Password = Password;
        _device.Password = "wrong";
        await _device.StartAsync(CancellationToken.None);
        await WaitForErrorAsync("rejected the password");
        var cover = new ShellyCover(_device, 0);

        // Act: send Open all the time while the report changes.
        _server.IsAuthenticationReported = false;
        await SendOpenUntilErrorChangedAsync().WaitAsync(TestTimeouts.Default);

        async Task SendOpenUntilErrorChangedAsync()
        {
            while (_device.StatusMessage?.Contains("authentication is disabled on the device", StringComparison.Ordinal) != true)
            {
                await Assert.ThrowsAnyAsync<HttpRequestException>(() => cover.OpenAsync(CancellationToken.None));
                await Task.Yield();
            }
        }

        // Assert
        Assert.Empty(_server.CommandRequests);
        Assert.False(_device.IsConnected);
        Assert.Equal(1, _server.FailedAuthentications);
    }

    [Fact]
    public async Task WhenHostChangesWithoutAPassword_ThenItAppliesAtOnce()
    {
        // Arrange
        await using var newServer = new FakeShellyServer();
        var cover = new ShellyCover(_device, 0);
        await cover.StopAsync(CancellationToken.None);

        // Act
        _device.HostAddress = newServer.HostAddress;
        await cover.StopAsync(CancellationToken.None);

        // Assert
        Assert.Single(_server.Executed);
        Assert.Single(newServer.Executed);
    }

    [Fact]
    public async Task WhenDeviceRedirectsToAHostWithoutAPassword_ThenItIsNotConnectedAndCommandsFail()
    {
        // Arrange
        await using var otherServer = new FakeShellyServer();
        _server.Password = Password;
        _server.RedirectLocation = "http://" + otherServer.HostAddress;
        _device.Password = "wrong";

        // Act
        await _device.StartAsync(CancellationToken.None);
        await WaitForErrorAsync("redirected");
        await Assert.ThrowsAnyAsync<HttpRequestException>(() => new ShellyCover(_device, 0).OpenAsync(CancellationToken.None));

        // Assert
        Assert.False(_device.IsConnected);
        Assert.Empty(otherServer.Requests);
    }

    [Fact]
    public async Task WhenAuthenticationIsDisabledAfterARejection_ThenStatusSaysSoAndItIsNotPolled()
    {
        // Arrange
        _server.Password = Password;
        _device.Password = "wrong";
        await _device.StartAsync(CancellationToken.None);
        await WaitForErrorAsync("rejected the password");
        var requestCount = _server.ProtectedRequestCount;

        // Act
        _server.Password = null;
        await WaitForErrorAsync("authentication is disabled on the device");

        // Assert
        Assert.False(_device.IsConnected);
        Assert.Equal(requestCount, _server.ProtectedRequestCount);
        Assert.Equal(1, _server.FailedAuthentications);
    }

    [Fact]
    public async Task WhenHostChanges_ThenItIsNotConnectedWhileTheNewPasswordIsChecked()
    {
        // Arrange
        await using var newServer = new FakeShellyServer { Password = "new password" };
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        newServer.ChallengeDelay = _ => gate.Task;
        _server.Password = Password;
        _device.Password = Password;
        await _device.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => _device.IsConnected);

        // Act
        _device.HostAddress = newServer.HostAddress;
        _device.Password = "new password";
        await _device.ApplyConfigurationAsync();
        await AsyncTestHelpers.WaitUntilAsync(() => newServer.IssuedNonceCount == 1);
        var isConnectedDuringCheck = _device.IsConnected;
        gate.SetResult();
        await AsyncTestHelpers.WaitUntilAsync(() => _device.IsConnected);

        // Assert
        Assert.False(isConnectedDuringCheck);
    }

    [Fact]
    public async Task WhenHostChangesBeforeTheFirstRegularPoll_ThenThePreviousConnectionDoesNotContactTheNewHost()
    {
        // Arrange
        await using var newServer = new FakeShellyServer { Password = "new password" };
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        newServer.ChallengeDelay = _ => gate.Task;
        _server.Password = Password;
        _device.Password = Password;

        // Raised by the connection itself, so its polls and its WebSocket only start after the change.
        var isChanged = false;
        ((System.ComponentModel.INotifyPropertyChanged)_device).PropertyChanged += (_, args) =>
        {
            if (isChanged || args.PropertyName != nameof(ShellyDevice.IsConnected) || !_device.IsConnected)
                return;

            isChanged = true;
            _device.HostAddress = newServer.HostAddress;
            _device.Password = "new password";
            _ = _device.ApplyConfigurationAsync();
        };

        // Act
        await _device.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => newServer.IssuedNonceCount >= 1);
        var isConnectedDuringCheck = _device.IsConnected;
        var firstTarget = newServer.Requests[0].Target;
        gate.SetResult();
        await AsyncTestHelpers.WaitUntilAsync(() => _device.IsConnected);

        // Assert
        Assert.False(isConnectedDuringCheck);
        Assert.Equal("/shelly", firstTarget);
        Assert.Equal(0, _server.FailedAuthentications + newServer.FailedAuthentications);
    }

    [Fact]
    public async Task WhenHostChangesWithoutAPasswordWhileConnected_ThenTheNewHostIsConnectedLikeANewDevice()
    {
        // Arrange
        await using var newServer = new FakeShellyServer();
        await _device.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => _device is { IsConnected: true, Covers.Length: 1 });
        var previousCover = _device.Covers[0];
        var wasDisconnected = false;
        ((System.ComponentModel.INotifyPropertyChanged)_device).PropertyChanged += (_, args) =>
            wasDisconnected |= args.PropertyName == nameof(ShellyDevice.IsConnected) && !_device.IsConnected && newServer.Requests.Count == 0;

        // Act
        _device.HostAddress = newServer.HostAddress;
        await AsyncTestHelpers.WaitUntilAsync(() =>
            newServer.Requests.Count > 0 && _device is { IsConnected: true, Covers.Length: 1 } && _device.Covers[0] != previousCover);

        // Assert
        Assert.True(wasDisconnected);
        Assert.Equal("/shelly", newServer.Requests[0].Target);
    }

    [Fact]
    public async Task WhenACommandIsSentToOldFirmware_ThenItIsNotReportedAsAWrongPassword()
    {
        // Arrange
        _server.Version = "1.0.1";
        _server.Password = Password;
        _device.Password = Password;
        await _device.StartAsync(CancellationToken.None);
        await WaitForErrorAsync("1.0.2");

        // Act
        var exception = await Assert.ThrowsAnyAsync<HttpRequestException>(
            () => new ShellyCover(_device, 0).StopAsync(CancellationToken.None));

        // Assert
        Assert.Contains("1.0.2", exception.Message);
        Assert.Equal(0, _server.FailedAuthentications);
    }

    [Fact]
    public async Task WhenTheDeviceStops_ThenTheWebSocketIsShownAsNotConnected()
    {
        // Arrange
        await _device.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => _device.IsWebSocketConnected);

        // Act
        await _device.StopAsync(CancellationToken.None);

        // Assert
        Assert.False(_device.IsWebSocketConnected);
        Assert.Null(_device.WebSocketStatusMessage);
    }

    [Fact]
    public async Task WhenFirmwareDoesNotReportAuthentication_ThenAPasswordIsProvenBeforeTheDeviceIsShownConnected()
    {
        // Arrange
        _server.Password = Password;
        _server.IsAuthenticationFieldOmitted = true;
        _device.Password = "wrong";
        var wasConnected = false;
        ((System.ComponentModel.INotifyPropertyChanged)_device).PropertyChanged += (_, args) =>
            wasConnected |= args.PropertyName == nameof(ShellyDevice.IsConnected) && _device.IsConnected;

        // Act
        await _device.StartAsync(CancellationToken.None);
        await WaitForErrorAsync("rejected the password");

        // Assert
        Assert.False(wasConnected);
    }

    [Fact]
    public async Task WhenAPollFails_ThenTheWebSocketStopsBeforeTheDeviceWaitsToRetry()
    {
        // Arrange
        _server.Password = Password;
        _device.Password = Password;
        await _device.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => _device is { IsConnected: true, IsWebSocketConnected: true });
        _device.RetryInterval = TimeSpan.FromMinutes(10);

        // Act
        _server.IsUnavailable = true;
        await AsyncTestHelpers.WaitUntilAsync(() => !_device.IsConnected);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => !_device.IsWebSocketConnected);

        // The fake device notices the closed connection on its own thread.
        await AsyncTestHelpers.WaitUntilAsync(() => _server.WebSocketCount == 0);
    }

    [Fact]
    public async Task WhenNoPasswordIsSetAndNoneIsRequired_ThenRequestsCarryNoAuthentication()
    {
        // Act
        await _device.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() =>
            _device is { IsConnected: true, Switches.Length: 1 } && _server.Executed.Contains("Shelly.GetStatus"));
        await _device.Switches[0].TurnOnAsync(CancellationToken.None);

        // Assert
        Assert.DoesNotContain(_server.Requests, request => request.Authorization is not null);
        Assert.DoesNotContain(_server.WebSocketFrames, frame => frame.TryGetProperty("auth", out _));
        Assert.Single(_server.CommandRequests);
    }

    [Fact]
    public async Task WhenWebSocketRejectsThePassword_ThenPollingAndCommandsContinue()
    {
        // Arrange
        _server.Password = Password;
        _server.WebSocketPassword = "other";
        _device.Password = Password;

        // Act
        await _device.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => _server.FailedAuthentications == 1);
        var executedCount = _server.Executed.Count;
        await AsyncTestHelpers.WaitUntilAsync(() => _server.Executed.Count > executedCount + 3);
        await _device.Covers[0].StopAsync(CancellationToken.None);

        // Assert
        Assert.True(_device.IsConnected);
        Assert.Equal(ServiceStatus.Running, _device.Status);
        Assert.Contains("/rpc/Cover.Stop?id=0", _server.Executed);
    }

    [Theory]
    [InlineData(Password)]
    [InlineData("wrong-secret")]
    public async Task WhenAuthenticationSucceedsOrFails_ThenPasswordAndHashesAreNeitherLoggedNorExposed(string password)
    {
        // Arrange
        _server.Password = Password;
        _device.Password = password;

        // Act
        await _device.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() =>
            _device.Status == ServiceStatus.Error || (_device.IsConnected && _server.Executed.Contains("Shelly.GetStatus")));
        var exception = await Record.ExceptionAsync(() => new ShellyCover(_device, 0).StopAsync(CancellationToken.None));

        // Assert
        var visible = string.Join('\n', _logger.Entries) + exception + _device.StatusMessage + string.Join('\n', _server.Requests.Select(request => request.Target));
        Assert.DoesNotContain(password, visible);
        Assert.DoesNotContain(FakeShellyServer.Hash($"admin:{FakeShellyServer.Realm}:{password}"), visible);
        Assert.DoesNotContain("response=", visible);
    }
}
