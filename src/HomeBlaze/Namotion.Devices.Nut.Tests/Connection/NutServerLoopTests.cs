using HomeBlaze.Abstractions;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.Nut.Tests.Testing;
using Namotion.Interceptor.Testing;
using Xunit;

namespace Namotion.Devices.Nut.Tests.Connection;

public class NutServerLoopTests
{
    private const string LoginRejectedMessage = "Login rejected. Check the username and password.";

    private static readonly DateTimeOffset Start = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

    // Distinct from the 10 s connect and request timeouts, so a test can tell the timers apart by their due time.
    private static readonly TimeSpan PollingInterval = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(10);

    private static readonly Dictionary<string, string> OnlineVariables = new()
    {
        ["ups.status"] = "OL CHRG",
        ["battery.charge"] = "95",
        ["battery.runtime"] = "1830",
        ["ups.realpower"] = "168",
    };

    private static readonly Dictionary<string, string> OnBatteryVariables = new()
    {
        ["ups.status"] = "OB LB",
        ["battery.charge"] = "20",
    };

    [Fact]
    public async Task WhenNoHostAddressIsConfigured_ThenStatusIsStoppedWithoutConnecting()
    {
        // Arrange
        await using var test = new TestServer();
        test.Server.HostAddress = " ";

        // Act
        await test.StartAsync();

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => test.Server.StatusMessage == "No host address configured",
            message: "The server should report the missing host address.");
        Assert.Equal(ServiceStatus.Stopped, test.Server.Status);
        Assert.Equal(0, test.Fake.ConnectionCount);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(65536)]
    public async Task WhenThePortIsOutOfRange_ThenStatusIsErrorWithoutConnecting(int port)
    {
        // Arrange
        await using var test = new TestServer();
        test.Server.Port = port;

        // Act
        await test.StartAsync();

        // Assert
        await test.WaitForErrorAsync("The port must be between 1 and 65535.");
        Assert.Equal(0, test.Fake.ConnectionCount);
    }

    [Fact]
    public async Task WhenServerListsTwoUps_ThenBothAreChildrenWithReadings()
    {
        // Arrange
        await using var test = new TestServer();
        test.Fake.SetUps("cyberpower", "CyberPower \"Main\" UPS", OnlineVariables);
        test.Fake.SetUps("eaton", "Eaton 5E", OnBatteryVariables);

        // Act
        await test.StartAsync();
        await test.WaitForPollAsync();

        // Assert
        Assert.Equal(ServiceStatus.Running, test.Server.Status);
        Assert.Null(test.Server.StatusMessage);
        Assert.Equal(Start, test.Server.LastUpdated);
        Assert.Equal(2, test.Server.DeviceCount);

        var cyberpower = test.Server.Devices["cyberpower"];
        Assert.Equal("CyberPower \"Main\" UPS", cyberpower.Description);
        Assert.True(cyberpower.IsConnected);
        Assert.Equal(0.95m, cyberpower.BatteryLevel);
        Assert.Equal(TimeSpan.FromSeconds(1830), cyberpower.RemainingBatteryRuntime);
        Assert.Equal(168m, cyberpower.Power);
        Assert.False(cyberpower.IsRunningOnBattery);

        var eaton = test.Server.Devices["eaton"];
        Assert.True(eaton.IsConnected);
        Assert.True(eaton.IsRunningOnBattery);
        Assert.True(eaton.IsBatteryLow);
        Assert.Equal(0.2m, eaton.BatteryLevel);
    }

    [Fact]
    public async Task WhenNoCredentialsAreConfigured_ThenNoLoginIsSent()
    {
        // Arrange
        await using var test = new TestServer();
        test.Fake.SetUps("cyberpower", "CyberPower", OnlineVariables);
        test.Server.Username = "monuser";
        test.Server.Password = " ";

        // Act
        await test.StartAsync();
        await test.WaitForPollAsync();

        // Assert
        var lines = test.Fake.ReceivedLines;
        Assert.Contains("LIST UPS", lines);
        Assert.DoesNotContain(lines, line => line.StartsWith("USERNAME", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, line => line.StartsWith("PASSWORD", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenCredentialsAreConfigured_ThenLoginIsSentBeforeListing()
    {
        // Arrange
        await using var test = new TestServer();
        test.Fake.SetUps("cyberpower", "CyberPower", OnlineVariables);
        test.Fake.RequireLogin("monuser", "se\"cret");
        test.Server.Username = "monuser";
        test.Server.Password = "se\"cret";

        // Act
        await test.StartAsync();
        await test.WaitForPollAsync();

        // Assert
        Assert.Equal(["USERNAME \"monuser\"", "PASSWORD \"se\\\"cret\"", "LIST UPS"], test.Fake.ReceivedLines.Take(3));
        Assert.Equal(ServiceStatus.Running, test.Server.Status);
    }

    [Fact]
    public async Task WhenLoginIsRejected_ThenStatusIsErrorAndItRetriesAfterRetryInterval()
    {
        // Arrange
        await using var test = new TestServer();
        test.Fake.SetUps("cyberpower", "CyberPower", OnlineVariables);
        test.Fake.RequireLogin("monuser", "secret");
        test.Server.Username = "monuser";
        test.Server.Password = "wrong";

        // Act
        await test.StartAsync();
        await test.WaitForErrorAsync(LoginRejectedMessage);
        await test.WaitForTimerAsync(RetryInterval, 1);
        var connectionCountBeforeRetry = test.Fake.ConnectionCount;
        test.Time.Advance(RetryInterval);

        // Assert
        Assert.Equal(1, connectionCountBeforeRetry);
        Assert.DoesNotContain("wrong", test.Server.StatusMessage, StringComparison.Ordinal);
        await AsyncTestHelpers.WaitUntilAsync(() => test.Fake.ConnectionCount == 2, message: "The server should retry after the retry interval.");
        Assert.DoesNotContain("LIST UPS", test.Fake.ReceivedLines);
    }

    [Fact]
    public async Task WhenTheUsernameContainsControlCharacters_ThenStatusIsErrorWithoutConnecting()
    {
        // Arrange
        await using var test = new TestServer();
        test.Server.Username = "mon\nuser";
        test.Server.Password = "secret";

        // Act
        await test.StartAsync();

        // Assert
        await test.WaitForErrorAsync("The username or password contains control characters.");
        Assert.Equal(0, test.Fake.ConnectionCount);
    }

    [Fact]
    public async Task WhenOneUpsIsStale_ThenOnlyThatUpsIsDisconnectedAndServerRuns()
    {
        // Arrange
        await using var test = new TestServer();
        test.Fake.SetUps("cyberpower", "CyberPower", OnlineVariables);
        test.Fake.SetUps("eaton", "Eaton 5E", OnBatteryVariables);
        test.Fake.SetError("eaton", "DATA-STALE");

        // Act
        await test.StartAsync();
        await test.WaitForPollAsync();

        // Assert
        Assert.Equal(ServiceStatus.Running, test.Server.Status);
        Assert.True(test.Server.IsConnected);
        Assert.True(test.Server.Devices["cyberpower"].IsConnected);
        Assert.Equal(0.95m, test.Server.Devices["cyberpower"].BatteryLevel);
        Assert.False(test.Server.Devices["eaton"].IsConnected);
        Assert.Null(test.Server.Devices["eaton"].BatteryLevel);
    }

    [Fact]
    public async Task WhenUpsIsAddedAndRemovedBetweenPolls_ThenExistingInstancesAreKept()
    {
        // Arrange
        await using var test = new TestServer();
        test.Fake.SetUps("cyberpower", "CyberPower", OnlineVariables);
        test.Fake.SetUps("eaton", "Eaton 5E", OnBatteryVariables);
        await test.StartAsync();
        await test.WaitForPollAsync();
        var cyberpower = test.Server.Devices["cyberpower"];

        // Act
        test.Fake.RemoveUps("eaton");
        test.Fake.SetUps("apc", "APC Back-UPS", OnlineVariables);
        await test.WaitForTimerAsync(PollingInterval, 1);
        test.Time.Advance(PollingInterval);
        await AsyncTestHelpers.WaitUntilAsync(
            () => test.Server.Devices.ContainsKey("apc"),
            message: "The server should add the new UPS.");

        // Assert
        Assert.Same(cyberpower, test.Server.Devices["cyberpower"]);
        Assert.False(test.Server.Devices.ContainsKey("eaton"));
        Assert.Equal(2, test.Server.DeviceCount);
    }

    [Fact]
    public async Task WhenNothingChangesBetweenPolls_ThenDevicesIsNotReassigned()
    {
        // Arrange
        await using var test = new TestServer();
        test.Fake.SetUps("cyberpower", "CyberPower", OnlineVariables);
        await test.StartAsync();
        await test.WaitForPollAsync();
        var devices = test.Server.Devices;

        // Act
        await test.WaitForTimerAsync(PollingInterval, 1);
        test.Time.Advance(PollingInterval);
        await AsyncTestHelpers.WaitUntilAsync(
            () => test.Server.LastUpdated == Start + PollingInterval,
            message: "The server should poll again.");

        // Assert
        Assert.Same(devices, test.Server.Devices);
    }

    [Fact]
    public async Task WhenTheServerDropsTheConnection_ThenItReconnectsAfterRetryInterval()
    {
        // Arrange
        await using var test = new TestServer();
        test.Fake.SetUps("cyberpower", "CyberPower", OnlineVariables);
        await test.StartAsync();
        await test.WaitForPollAsync();

        // Act
        await test.Fake.DropConnectionsAsync();
        await test.WaitForTimerAsync(PollingInterval, 1);
        test.Time.Advance(PollingInterval);
        await test.WaitForErrorAsync(string.Empty);
        var isUpsConnectedAfterError = test.Server.Devices["cyberpower"].IsConnected;
        await test.WaitForTimerAsync(RetryInterval, 1);
        test.Time.Advance(RetryInterval);

        // Assert
        Assert.False(isUpsConnectedAfterError);
        await AsyncTestHelpers.WaitUntilAsync(
            () => test.Server.Status == ServiceStatus.Running && test.Server.Devices["cyberpower"].IsConnected,
            message: "The server should reconnect and poll.");
        Assert.Equal(2, test.Fake.ConnectionCount);
    }

    [Fact]
    public async Task WhenTheServerNeverAnswers_ThenStatusIsErrorAfterRequestTimeout()
    {
        // Arrange
        await using var test = new TestServer();
        test.Fake.SetUps("cyberpower", "CyberPower", OnlineVariables);
        test.Fake.NeverAnswer = true;
        await test.StartAsync();

        // Act: the connect timeout and the timeout of the LIST UPS request.
        await test.WaitForTimerAsync(RequestTimeout, 2);
        test.Time.Advance(RequestTimeout);

        // Assert
        await test.WaitForErrorAsync("The NUT server did not answer in time.");
        Assert.False(test.Server.IsConnected);
        await test.WaitForTimerAsync(RetryInterval, 1);
        Assert.Equal(1, test.Fake.ConnectionCount);
    }

    [Fact]
    public async Task WhenTheServerClosesMidResponse_ThenStatusIsErrorAndItRetries()
    {
        // Arrange
        await using var test = new TestServer();
        test.Fake.SetUps("cyberpower", "CyberPower", OnlineVariables);
        test.Fake.CloseMidResponse = true;
        await test.StartAsync();

        // Act
        await test.WaitForErrorAsync(string.Empty);
        await test.WaitForTimerAsync(RetryInterval, 1);
        test.Fake.CloseMidResponse = false;
        test.Time.Advance(RetryInterval);

        // Assert
        await test.WaitForPollAsync();
        Assert.Equal(2, test.Fake.ConnectionCount);
        Assert.Equal(ServiceStatus.Running, test.Server.Status);
    }

    [Fact]
    public async Task WhenTheHostAddressChanges_ThenDevicesAreClearedAndItReconnects()
    {
        // Arrange
        await using var other = new FakeUpsd();
        other.SetUps("eaton", "Eaton 5E", OnBatteryVariables);
        await using var test = new TestServer();
        test.Fake.SetUps("cyberpower", "CyberPower", OnlineVariables);
        await test.StartAsync();
        await test.WaitForPollAsync();

        // Act
        test.Server.Port = other.Port;
        await test.Server.ApplyConfigurationAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(
            () => test.Server.Devices.ContainsKey("eaton") && test.Server.IsConnected,
            message: "The server should connect to the new port and poll.");

        // Assert
        Assert.False(test.Server.Devices.ContainsKey("cyberpower"));
        Assert.Equal(1, test.Server.DeviceCount);
        Assert.Equal(1, other.ConnectionCount);
        Assert.Contains("LOGOUT", test.Fake.ReceivedLines);
    }

    [Fact]
    public async Task WhenStopped_ThenLogoutIsSentAndStatusIsStopped()
    {
        // Arrange
        await using var test = new TestServer();
        test.Fake.SetUps("cyberpower", "CyberPower", OnlineVariables);
        await test.StartAsync();
        await test.WaitForPollAsync();

        // Act
        await test.Server.StopAsync(CancellationToken.None);

        // Assert
        Assert.Equal("LOGOUT", test.Fake.ReceivedLines[^1]);
        Assert.Equal(ServiceStatus.Stopped, test.Server.Status);
        Assert.False(test.Server.IsConnected);
        Assert.False(test.Server.Devices["cyberpower"].IsConnected);
        Assert.Null(test.Server.Devices["cyberpower"].BatteryLevel);
    }

    [Theory]
    [InlineData(0, NutServer.DefaultPollingIntervalSeconds)]
    [InlineData(-5, NutServer.DefaultPollingIntervalSeconds)]
    [InlineData(0.5, NutServer.MinimumIntervalSeconds)]
    [InlineData(60, 60)]
    [InlineData(7200, NutServer.MaximumIntervalSeconds)]
    public void WhenIntervalIsOutOfRange_ThenItIsClamped(double configuredSeconds, int expectedSeconds)
    {
        // Act
        var effective = NutServer.GetEffectiveInterval(TimeSpan.FromSeconds(configuredSeconds), NutServer.DefaultPollingIntervalSeconds);

        // Assert
        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), effective);
    }

    /// <summary>
    /// A <see cref="NutServer"/> pointed at its own <see cref="FakeUpsd"/>. Disposing stops the server before the fake,
    /// so the loop never talks to a disposed fake.
    /// </summary>
    private sealed class TestServer : IAsyncDisposable
    {
        internal TestServer()
        {
            Server = new NutServer(NullLogger<NutServer>.Instance)
            {
                HostAddress = "127.0.0.1",
                Port = Fake.Port,
                PollingInterval = PollingInterval,
                RetryInterval = RetryInterval,
                TimeProvider = Time
            };
        }

        internal FakeUpsd Fake { get; } = new();

        internal NutServer Server { get; }

        internal CountingTimeProvider Time { get; } = new(Start);

        internal Task StartAsync() => Server.StartAsync(CancellationToken.None);

        internal Task WaitForPollAsync() =>
            AsyncTestHelpers.WaitUntilAsync(
                () => Server.IsConnected && Server.LastUpdated is not null,
                message: "The server should connect and poll.");

        /// <summary>
        /// Waits until the loop created its <paramref name="count"/>th timer due after <paramref name="dueTime"/>, so
        /// that advancing the time by it fires that timer.
        /// </summary>
        internal Task WaitForTimerAsync(TimeSpan dueTime, int count) =>
            AsyncTestHelpers.WaitUntilAsync(
                () => Time.DueTimes.Count(time => time == dueTime) >= count,
                message: $"The server should wait on timer {count} of {dueTime}.");

        /// <summary>Waits for the error status with a message starting with <paramref name="message"/>; the message is written after the status.</summary>
        internal Task WaitForErrorAsync(string message) =>
            AsyncTestHelpers.WaitUntilAsync(
                () => Server.Status == ServiceStatus.Error && Server.StatusMessage?.StartsWith(message, StringComparison.Ordinal) == true,
                () => $"The server should report an error starting with '{message}', not '{Server.StatusMessage}'.");

        public async ValueTask DisposeAsync()
        {
            await Server.StopAsync(CancellationToken.None);
            Server.Dispose();
            await Fake.DisposeAsync();
        }
    }
}
