using System.Collections.Concurrent;
using System.Text;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Devices.Energy;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.Wallbox.Model;
using Namotion.Devices.Wallbox.Tests.Testing;
using Namotion.Interceptor.Testing;
using Xunit;

namespace Namotion.Devices.Wallbox.Tests.Service;

public class WallboxChargerServiceTests
{
    [Fact]
    public async Task WhenTheServiceStarts_ThenItReadsTheStatusOnceUntilThePollingIntervalHasPassed()
    {
        // Arrange
        var statusReads = 0;
        var (charger, _) = TestCharger.Create(() =>
        {
            Interlocked.Increment(ref statusReads);
            return Task.FromResult("""{"status_id":194}""");
        });
        using var service = charger;
        charger.Email = "user@example.com";
        charger.Password = "password";
        charger.PollingInterval = TestTimeouts.Default;

        // Act: a second read would follow at once.
        await charger.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => charger.Status == ServiceStatus.Running);
        var secondRead = await Record.ExceptionAsync(() =>
            AsyncTestHelpers.WaitUntilAsync(() => Volatile.Read(ref statusReads) > 1, timeout: TimeSpan.FromMilliseconds(500)));
        await charger.StopAsync(CancellationToken.None);

        // Assert
        Assert.IsType<TimeoutException>(secondRead);
        Assert.Equal(1, statusReads);
    }

    [Fact]
    public async Task WhenTheSerialNumberChangesWhileTheServiceRuns_ThenTheWriteThrowsAndTheServiceKeepsReadingTheFormerNumber()
    {
        // Arrange: the polling interval is long, so that only the applied configuration starts the next read.
        var statusReads = 0;
        var (charger, handler) = TestCharger.Create(() =>
        {
            Interlocked.Increment(ref statusReads);
            return Task.FromResult("""{"status_id":194}""");
        });
        using var service = charger;
        charger.Email = "user@example.com";
        charger.Password = "password";
        charger.PollingInterval = TimeSpan.FromHours(1);
        await charger.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => charger.Status == ServiceStatus.Running && charger.LastUpdated is not null);

        // Act
        var exception = Record.Exception(() => charger.SerialNumber = "670000");
        await charger.ApplyConfigurationAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => Volatile.Read(ref statusReads) == 2 && charger.Status == ServiceStatus.Running);
        await charger.StopAsync(CancellationToken.None);

        // Assert
        Assert.Equal(WallboxCharger.SerialNumberChangeMessage, Assert.IsType<InvalidOperationException>(exception).Message);
        Assert.Equal(TestCharger.SerialNumber, charger.SerialNumber);
        Assert.All(TestCharger.GetRequestsWithoutSignIn(handler), request => Assert.Contains($"/{TestCharger.SerialNumber}", request));
    }

    [Fact]
    public async Task WhenTheConfigurationChangesWhileTheServiceRuns_ThenANewClientSignsIn()
    {
        // Arrange: the polling interval is long, so that only the applied configuration starts the next read.
        var statusReads = 0;
        var (charger, handler) = TestCharger.Create(() =>
        {
            Interlocked.Increment(ref statusReads);
            return Task.FromResult("""{"status_id":194}""");
        });
        using var service = charger;
        charger.Email = "user@example.com";
        charger.Password = "password";
        charger.PollingInterval = TimeSpan.FromHours(1);
        await charger.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => charger.Status == ServiceStatus.Running && charger.LastUpdated is not null);

        // Act
        charger.Password = "new-password";
        await charger.ApplyConfigurationAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => Volatile.Read(ref statusReads) == 2);
        await charger.StopAsync(CancellationToken.None);

        // Assert
        Assert.Equal(2, CountSignIns(handler));
    }

    [Fact]
    public async Task WhenAPollOfThePollingLoopFails_ThenTheServiceSendsNoRequestUntilTheRetryIntervalHasPassedOrTheConfigurationChanges()
    {
        // Arrange: the first status read succeeds and every later one fails.
        var statusReads = 0;
        var (charger, handler) = TestCharger.Create(() => Interlocked.Increment(ref statusReads) == 1
            ? Task.FromResult("""{"status_id":194}""")
            : Task.FromException<string>(new HttpRequestException("No route to host.")));
        using var service = charger;
        charger.Email = "user@example.com";
        charger.Password = "password";
        charger.PollingInterval = TimeSpan.FromMilliseconds(1);
        charger.RetryInterval = TimeSpan.FromHours(1);
        await charger.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => Volatile.Read(ref statusReads) >= 2 && charger.Status == ServiceStatus.Error);

        // Act: a retry would follow at once.
        var retry = await Record.ExceptionAsync(() => AsyncTestHelpers.WaitUntilAsync(
            () => Volatile.Read(ref statusReads) > 2 || CountSignIns(handler) > 1, timeout: TimeSpan.FromMilliseconds(500)));
        var failedStatus = (charger.Status, charger.IsConnected);
        charger.Password = "new-password";
        await charger.ApplyConfigurationAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => CountSignIns(handler) == 2 && Volatile.Read(ref statusReads) == 3);
        await charger.StopAsync(CancellationToken.None);

        // Assert
        Assert.IsType<TimeoutException>(retry);
        Assert.Equal((ServiceStatus.Error, false), failedStatus);
    }

    [Fact]
    public async Task WhenTheServiceStops_ThenTheChargerIsDisconnectedAndACommandIsRefusedWithoutARequest()
    {
        // Arrange
        var (charger, handler) = TestCharger.Create(() => Task.FromResult("""{"status_id":194}"""));
        using var service = charger;
        charger.Email = "user@example.com";
        charger.Password = "password";
        charger.PollingInterval = TimeSpan.FromHours(1);
        await charger.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => charger.Status == ServiceStatus.Running && charger.IsConnected);
        var requestCount = handler.Requests.Count;

        // Act
        await charger.StopAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => charger.Status == ServiceStatus.Stopped);
        var exception = await Record.ExceptionAsync(() => charger.PauseChargingAsync(CancellationToken.None));

        // Assert
        Assert.False(charger.IsConnected);
        Assert.Null(charger.ControlStatus);
        Assert.False(charger.PauseCharging_IsEnabled);
        Assert.Equal(WallboxChargerStatus.Charging, charger.ChargerStatus);
        Assert.Contains("not connected", Assert.IsType<InvalidOperationException>(exception).Message);
        Assert.Equal(requestCount, handler.Requests.Count);
    }

    [Fact]
    public async Task WhenTheConfigurationIsClearedWhileTheServiceRuns_ThenTheChargerIsDisconnectedUntilTheConfigurationIsSetAgain()
    {
        // Arrange
        var (charger, handler) = TestCharger.Create(() => Task.FromResult("""{"status_id":194}"""));
        using var service = charger;
        charger.Email = "user@example.com";
        charger.Password = "password";
        charger.PollingInterval = TimeSpan.FromHours(1);
        await charger.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => charger.Status == ServiceStatus.Running && charger.IsConnected);

        // Act
        charger.Password = string.Empty;
        await charger.ApplyConfigurationAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => charger.StatusMessage?.StartsWith("Missing configuration", StringComparison.Ordinal) == true);
        var missingConfiguration = (charger.IsConnected, charger.StatusMessage, charger.ControlStatus, charger.PauseCharging_IsEnabled);
        var requestCount = handler.Requests.Count;
        var exception = await Record.ExceptionAsync(() => charger.PauseChargingAsync(CancellationToken.None));
        var requestCountAfterCommand = handler.Requests.Count;

        charger.Password = "new-password";
        await charger.ApplyConfigurationAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => charger.Status == ServiceStatus.Running && charger.IsConnected);
        await charger.StopAsync(CancellationToken.None);

        // Assert
        Assert.Equal((false, "Missing configuration (email, password, or serial number)", (VehicleChargerControlStatus?)null, false), missingConfiguration);
        Assert.Contains("not connected", Assert.IsType<InvalidOperationException>(exception).Message);
        Assert.Equal(requestCount, requestCountAfterCommand);
    }

    [Fact]
    public async Task WhenTheServiceStopsWhileItWaitsToRetryAFailedConnection_ThenItsStatusIsStopped()
    {
        // Arrange
        var (charger, _) = TestCharger.Create(() => Task.FromException<string>(new HttpRequestException("No route to host.")));
        using var service = charger;
        charger.Email = "user@example.com";
        charger.Password = "password";
        charger.RetryInterval = TimeSpan.FromHours(1);
        await charger.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => charger.Status == ServiceStatus.Error);

        // Act
        await charger.StopAsync(CancellationToken.None);

        // Assert
        Assert.Equal(ServiceStatus.Stopped, charger.Status);
        Assert.Null(charger.StatusMessage);
    }

    [Fact]
    public async Task WhenTheServiceStartsWithoutAClient_ThenItCreatesOneThatSignsInAndPolls()
    {
        // Arrange
        var handler = new StubHandler(request => request.RequestUri!.AbsoluteUri == TestCharger.SignInUrl ? TestCharger.SignIn : """{"status_id":194}""");
        using var charger = CreateWithoutClient(handler);
        charger.PollingInterval = TimeSpan.FromHours(1);

        // Act
        await charger.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => charger.Status == ServiceStatus.Running && charger.IsConnected);
        await charger.StopAsync(CancellationToken.None);

        // Assert
        Assert.Equal(1, CountSignIns(handler));
        Assert.Equal(WallboxChargerStatus.Charging, charger.ChargerStatus);
        Assert.Single(TestCharger.GetRequestsWithoutSignIn(handler), request => request.Contains($"/chargers/status/{TestCharger.SerialNumber}"));
    }

    [Fact]
    public async Task WhenTheCredentialsAreMissingAfterAFailedPollAndThenSetAgain_ThenANewClientSignsInWithTheNewCredentials()
    {
        // Arrange: every status read fails, so the service waits the retry interval with the client that has signed in. That client renews
        // its token with the refresh token, so only a new client signs in with the password.
        var signIns = new ConcurrentQueue<string>();
        var signIn = TestCharger.CreateSignIn("test-token", refreshToken: "refresh-token");
        var handler = new StubHandler(string (request) =>
        {
            switch (request.RequestUri!.AbsoluteUri)
            {
                case TestCharger.SignInUrl:
                    signIns.Enqueue(Encoding.UTF8.GetString(Convert.FromBase64String(request.Headers.Authorization!.Parameter!)));
                    return signIn;
                case TestCharger.RefreshUrl:
                    return signIn;
                default:
                    throw new HttpRequestException("No route to host.");
            }
        });
        using var charger = CreateWithoutClient(handler);
        charger.RetryInterval = TimeSpan.FromMilliseconds(10);
        await charger.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => charger.Status == ServiceStatus.Error);

        // Act: the password is written before the configuration is applied, so the retry finds it missing.
        charger.Password = string.Empty;
        await AsyncTestHelpers.WaitUntilAsync(() => charger.StatusMessage?.StartsWith("Missing configuration", StringComparison.Ordinal) == true);
        charger.Password = "new-password";
        await charger.ApplyConfigurationAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => signIns.Count >= 2);
        await charger.StopAsync(CancellationToken.None);

        // Assert
        Assert.Equal(["user@example.com:password", "user@example.com:new-password"], signIns);
    }

    [Fact]
    public async Task WhenTheStatusOfACommandArrivesAfterTheServiceStopped_ThenTheChargerStaysDisconnectedAndStopped()
    {
        // Arrange: the poll of the service answers at once, the status read after the command waits.
        var commandStatus = new PendingAnswer();
        var statusReads = 0;
        var (charger, _) = TestCharger.Create(() =>
            Interlocked.Increment(ref statusReads) == 1 ? Task.FromResult("""{"status_id":194}""") : commandStatus.RequestAsync());
        using var service = charger;
        charger.Email = "user@example.com";
        charger.Password = "password";
        charger.PollingInterval = TimeSpan.FromHours(1);
        await charger.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => charger.Status == ServiceStatus.Running && charger.IsConnected);
        var sending = charger.PauseChargingAsync(CancellationToken.None);
        await commandStatus.Requested.WaitAsync(TestTimeouts.Default);

        // Act
        await charger.StopAsync(CancellationToken.None);
        commandStatus.Set("""{"status_id":182}""");
        await sending.WaitAsync(TestTimeouts.Default);
        var lateWrite = await Record.ExceptionAsync(() => AsyncTestHelpers.WaitUntilAsync(
            () => charger.IsConnected || charger.ChargerStatus != WallboxChargerStatus.Charging, timeout: TimeSpan.FromMilliseconds(500)));

        // Assert
        Assert.IsType<TimeoutException>(lateWrite);
        Assert.False(charger.IsConnected);
        Assert.Equal(ServiceStatus.Stopped, charger.Status);
        Assert.Null(charger.StatusMessage);
        Assert.False(charger.PauseCharging_IsEnabled);
    }

    private static WallboxCharger CreateWithoutClient(StubHandler handler) =>
        new(new StubHttpClientFactory(handler), NullLogger<WallboxCharger>.Instance)
        {
            SerialNumber = TestCharger.SerialNumber,
            Email = "user@example.com",
            Password = "password"
        };

    private static int CountSignIns(StubHandler handler) =>
        handler.Requests.Count(request => request.Contains(TestCharger.SignInUrl, StringComparison.Ordinal));
}
